namespace Bilrost.Csv;

using System.Text;

using Bilrost;

using nietras.SeparatedValues;

/// <summary>
/// Span-first CSV writer. The parser is hidden: callers pass a neutral <see cref="CsvSpec"/>
/// and fill a neutral <see cref="CsvWriterRow"/>, so no CSV library type appears in the public
/// API. The whole chunk is rendered row by row into the parser's pooled buffer and flushed to
/// the stream in one pass per chunk. The header row is written once, before the first data row.
/// <para>
/// Rows are ref structs, so each row is created, filled and disposed inside a synchronous
/// helper; the async loop only awaits the flush. No row, span, or ref struct local is
/// preserved across an await.
/// </para>
/// </summary>
/// <typeparam name="T">The item type to write.</typeparam>
public sealed class SepCsvWriter<T> : IItemWriter<T>, IAsyncDisposable
{
    private readonly Stream _stream;
    private readonly CsvSpec _spec;
    private readonly CsvWriterOptions _options;
    private readonly CsvRowAction<T> _write;

    private StreamWriter? _writer;
    private SepWriter? _sepWriter;
    private bool _disposed;

    /// <summary>
    /// Creates a writer over a stream. The stream is disposed with the writer.
    /// </summary>
    /// <param name="stream">Target stream.</param>
    /// <param name="spec">Separator and culture, implementation-neutral.</param>
    /// <param name="write">Fills one row from one item.</param>
    /// <param name="options">Writer options; defaults to <see cref="CsvWriterOptions"/>.</param>
    public SepCsvWriter(Stream stream, CsvSpec spec, CsvRowAction<T> write, CsvWriterOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(write);

        _stream = stream;
        _spec = spec;
        _write = write;
        _options = options ?? new CsvWriterOptions();
    }

    /// <inheritdoc />
    public async ValueTask WriteAsync(ReadOnlyMemory<T> items, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (items.Length == 0)
        {
            return;
        }

        EnsureWriter();
        var sepWriter = _sepWriter!;
        for (int i = 0; i < items.Length; i++)
        {
            // Synchronous statement: the row is built and flushed to the parser buffer here.
            WriteRow(sepWriter, items.Span[i]);
        }

        // One pass to the stream for the whole chunk.
        await sepWriter.FlushAsync(cancellationToken).ConfigureAwait(false);
        await _writer!.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private void WriteRow(SepWriter sepWriter, T item)
    {
        var row = new CsvWriterRow(sepWriter.NewRow());
        _write(row, item);
        row.Dispose();   // the parser emits the row when the row is disposed
    }

    private void EnsureWriter()
    {
        if (_sepWriter is not null)
        {
            return;
        }

        Encoding encoding = _options.Encoding ?? Encoding.UTF8;
        _writer = new StreamWriter(_stream, encoding, Math.Max(_options.BufferSize, 1024), leaveOpen: true);
        SepWriterOptions sepOptions = new()
        {
            Sep = Sep.New(_spec.Separator),
            CultureInfo = _spec.Culture,
            WriteHeader = _options.WriteHeader,
            AsyncContinueOnCapturedContext = false,
        };
        _sepWriter = SepWriterExtensions.To(sepOptions, _writer, leaveOpen: true);
        if (_options.WriteHeader && _options.Header is string header && header.Length > 0)
        {
            _sepWriter.Header.Add(SplitHeader(header, _spec.Separator));
        }
    }

    // Header names are split by scanning for the separator: no string.Split.
    private static string[] SplitHeader(string header, char separator)
    {
        List<string> names = new();
        var rest = header.AsSpan();
        while (true)
        {
            int index = rest.IndexOf(separator);
            if (index < 0)
            {
                names.Add(rest.ToString());
                break;
            }

            names.Add(rest.Slice(0, index).ToString());
            rest = rest.Slice(index + 1);
        }

        return names.ToArray();
    }

    /// <summary>Disposes the parser, the stream writer, and the stream.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _sepWriter?.Dispose();
        _writer?.Dispose();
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

        if (_sepWriter is not null)
        {
            await _sepWriter.DisposeAsync().ConfigureAwait(false);
        }

        if (_writer is not null)
        {
            await _writer.DisposeAsync().ConfigureAwait(false);
        }

        await _stream.DisposeAsync().ConfigureAwait(false);
        _disposed = true;
        GC.SuppressFinalize(this);
    }
}