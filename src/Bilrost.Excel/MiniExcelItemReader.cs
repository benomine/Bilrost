namespace Bilrost.Excel;

using Bilrost;

using MiniExcelLibs;

/// <summary>
/// Streaming Excel (xlsx) reader built on MiniExcel. Rows are streamed one by one through
/// MiniExcel's async enumerable (<c>QueryAsync</c> yields <c>IDictionary&lt;string, object&gt;</c>
/// rows), so no page list is materialized. The consumed row number is persisted in the
/// <see cref="ExecutionContext"/> for restart.
/// <para>
/// The contract signature has no mapper, which cannot produce <c>T</c>; the mapper
/// <see cref="Func{TResult, T}"/> over the row dictionary is added as a constructor parameter
/// (documented deviation).
/// </para>
/// </summary>
/// <typeparam name="T">The item type produced from one row.</typeparam>
public sealed class MiniExcelItemReader<T> : IItemReader<T>, IAsyncDisposable
{
    /// <summary>ExecutionContext key holding the last consumed data row number.</summary>
    public const string RowCursorKey = "batch.reader.excel.row";

    private readonly Stream _stream;
    private readonly string _sheetName;
    private readonly MiniExcelReaderOptions _options;
    private readonly Func<IDictionary<string, object?>, T> _mapper;

    private IAsyncEnumerator<object>? _enumerator;
    private long _resumeToRow;
    private long _consumedRows;
    private long _skipRemaining;
    private bool _disposed;

    /// <summary>
    /// Creates a reader over an xlsx stream. The stream is disposed with the reader.
    /// </summary>
    /// <param name="stream">Source xlsx stream; must be seekable to replay on resume.</param>
    /// <param name="sheetName">Sheet to read; empty string takes the first sheet.</param>
    /// <param name="mapper">Builds the item from one row dictionary.</param>
    /// <param name="options">Reader options; defaults to <see cref="MiniExcelReaderOptions"/>.</param>
    public MiniExcelItemReader(Stream stream, string sheetName, Func<IDictionary<string, object?>, T> mapper, MiniExcelReaderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(mapper);

        _stream = stream;
        _sheetName = sheetName;
        _mapper = mapper;
        _options = options ?? new MiniExcelReaderOptions();
        _skipRemaining = Math.Max(0, _options.SkipRows);
    }

    /// <summary>Data rows consumed so far (title row not counted).</summary>
    public long RowsRead => _consumedRows;

    /// <inheritdoc />
    public async ValueTask<T?> ReadAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _enumerator ??= MiniExcel.QueryAsync(_stream, _options.HasTitle, _sheetName, ExcelType.XLSX, "A1", null, cancellationToken).GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            if (!await _enumerator.MoveNextAsync().ConfigureAwait(false))
            {
                return default;
            }

            switch (MapRow(out T? item))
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
    /// Restores the cursor: rows up to the persisted number are consumed without mapping.
    /// The stream is rewound to position 0 when it is seekable.
    /// </summary>
    public void Restore(ExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Contains(RowCursorKey))
        {
            _resumeToRow = context.GetAsLong(RowCursorKey);
            // Le curseur est un nombre de lignes à rejouer : le compteur repart de 0,
            // sinon la première ligne reluée serait comptée comme déjà consommée.
            _consumedRows = 0;
            ResetSource();
        }
    }

    /// <summary>Persists the last consumed data row number.</summary>
    public void Save(ExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Put(RowCursorKey, _consumedRows);
    }

    // Synchronous section: the row dictionary is read inside this non-async function.
    private Outcome MapRow(out T? item)
    {
        var row = (IDictionary<string, object?>)_enumerator!.Current;
        item = default;

        if (_consumedRows < _resumeToRow)
        {
            _consumedRows++;
            return Outcome.Skip;
        }

        _consumedRows++;

        if (_skipRemaining > 0)
        {
            _skipRemaining--;
            return Outcome.Skip;
        }

        var mapped = _mapper(row);
        if (mapped is null)
        {
            return Outcome.Skip;
        }

        item = mapped;
        return Outcome.Item;
    }

    private void ResetSource()
    {
        _enumerator?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _enumerator = null;
        if (_stream.CanSeek)
        {
            _stream.Seek(0, SeekOrigin.Begin);
        }
    }

    /// <summary>Disposes the enumerator and the stream.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _enumerator?.DisposeAsync().AsTask().GetAwaiter().GetResult();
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

        if (_enumerator is not null)
        {
            await _enumerator.DisposeAsync().ConfigureAwait(false);
        }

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