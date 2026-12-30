namespace Bifrost.Csv;

using System.Text;

using Bifrost;

using nietras.SeparatedValues;

/// <summary>
/// Span-first CSV reader. The parser is hidden: callers pass a neutral <see cref="CsvSpec"/>
/// and receive a neutral <see cref="CsvRow"/>, so no CSV library type appears in the public
/// API. Rows are handed out as span slices: no <c>string.Split</c>, no regex, no allocation
/// per row. The physical line number of each row is persisted in the
/// <see cref="ExecutionContext"/> so a step can resume where it stopped.
/// <para>
/// Rows are ref structs, so a row is only touched inside synchronous helpers: the async loop
/// awaits <c>MoveNextAsync</c> and then calls a non-async mapping method. No span, row, or ref
/// struct local is preserved across an await.
/// </para>
/// </summary>
/// <typeparam name="T">The item type produced by the row mapper.</typeparam>
public sealed class SepCsvReader<T> : IItemReader<T>, IAsyncDisposable
{
    /// <summary>ExecutionContext key holding the last consumed physical line number.</summary>
    public const string LineCursorKey = "batch.reader.csv.line";

    private readonly Stream _stream;
    private readonly CsvSpec _spec;
    private readonly CsvReaderOptions _options;
    private readonly CsvRowFunc<T> _mapper;

    private StreamReader? _reader;
    private SepReader? _sepReader;
    private long _resumeToLine;
    private long _consumedLines;
    private int _skipRemaining;
    private bool _disposed;

    /// <summary>
    /// Creates a reader over a stream. The stream is disposed with the reader.
    /// </summary>
    /// <param name="stream">Source stream; re-read from position 0 on resume.</param>
    /// <param name="spec">Separator and culture, implementation-neutral.</param>
    /// <param name="mapper">Row mapper, applied inside a synchronous scope.</param>
    /// <param name="options">Reader options; defaults to <see cref="CsvReaderOptions"/>.</param>
    public SepCsvReader(Stream stream, CsvSpec spec, CsvRowFunc<T> mapper, CsvReaderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(mapper);

        _stream = stream;
        _spec = spec;
        _mapper = mapper;
        _options = options ?? new CsvReaderOptions();
        _skipRemaining = Math.Max(0, _options.SkipLines);
    }

    /// <summary>Physical lines consumed so far (header line counted when present).</summary>
    public long LinesRead => _consumedLines;

    /// <inheritdoc />
    public async ValueTask<T?> ReadAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_sepReader is null)
        {
            Encoding encoding = _options.Encoding ?? Encoding.UTF8;
            int bufferSize = Math.Max(_options.BufferSize, 1024);
            _reader = new StreamReader(_stream, encoding, true, bufferSize, leaveOpen: true);
            SepReaderOptions sepOptions = new()
            {
                Sep = Sep.New(_spec.Separator),
                HasHeader = _options.HasHeader,
                InitialBufferLength = bufferSize,
                CultureInfo = _spec.Culture,
                AsyncContinueOnCapturedContext = false,
            };
            _sepReader = await SepReaderExtensions.FromAsync(sepOptions, _reader, leaveOpen: true, cancellationToken).ConfigureAwait(false);
        }

        while (true)
        {
            if (!await _sepReader.MoveNextAsync(cancellationToken).ConfigureAwait(false))
            {
                return default;
            }

            switch (MapRow(_sepReader, out T? item))
            {
                case Outcome.Item:
                    return item;
                case Outcome.End:
                    return default;
                default:
                    continue;
            }
        }
    }

    /// <summary>
    /// Restores the cursor: rows whose physical lines are at or below the persisted number
    /// are consumed without mapping. The source stream must be seekable to replay it.
    /// </summary>
    public void Restore(ExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Contains(LineCursorKey))
        {
            _resumeToLine = context.GetAsLong(LineCursorKey);
            _consumedLines = _resumeToLine;
            ResetSource();
        }
    }

    /// <summary>Persists the last consumed physical line number.</summary>
    public void Save(ExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Put(LineCursorKey, _consumedLines);
    }

    // Synchronous section: the parser row and its column spans are created and consumed
    // entirely inside this non-async function.
    private Outcome MapRow(SepReader sepReader, out T? item)
    {
        var row = sepReader.Current;
        int lineTo = row.LineNumberToExcl;
        item = default;

        // The cursor holds the exclusive end line of the last consumed row. A row is skipped
        // only when it was fully consumed, so a row starting exactly at the cursor is mapped:
        // comparing the start line would drop the row right after the checkpoint.
        if (lineTo <= _resumeToLine)
        {
            return Outcome.Skip;
        }

        _consumedLines = lineTo;
        if (_skipRemaining > 0)
        {
            _skipRemaining--;
            return Outcome.Skip;
        }

        var mapped = _mapper(new CsvRow(row));
        if (mapped is null)
        {
            return Outcome.Skip;
        }

        item = mapped;
        return Outcome.Item;
    }

    private void ResetSource()
    {
        _sepReader?.Dispose();
        _sepReader = null;
        _reader?.Dispose();
        _reader = null;
        if (_stream.CanSeek)
        {
            _stream.Seek(0, SeekOrigin.Begin);
        }
    }

    /// <summary>Disposes the parser, the stream reader, and the stream.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _sepReader?.Dispose();
        _reader?.Dispose();
        _stream.Dispose();
        _disposed = true;
        GC.SuppressFinalize(this);
    }

    /// <inheritdoc cref="IAsyncDisposable.DisposeAsync" />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _sepReader?.Dispose();
        _reader?.Dispose();

        await _stream.DisposeAsync().ConfigureAwait(false);
        _disposed = true;
        GC.SuppressFinalize(this);
    }

    private enum Outcome
    {
        Item,
        Skip,
        End,
    }
}