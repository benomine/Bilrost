namespace Bilrost.Excel;

using Bilrost;

using MiniExcelLibs;

/// <summary>
/// Excel (xlsx) writer built on MiniExcel. MiniExcel cannot append rows to a sheet that
/// already exists (<c>InsertAsync</c> either throws "Sheet already exists" or replaces the
/// sheet), so the writer keeps the chunks it has been given and rewrites the whole sheet with
/// <c>SaveAsAsync</c> on every chunk: the header stays the first row, rows stay in chunk order,
/// and the final file is a single complete sheet. A job with one chunk is a single pass.
/// Rows are held as the <see cref="ReadOnlyMemory{T}"/> chunks received, never copied.
/// </summary>
/// <typeparam name="T">The item type to write.</typeparam>
public sealed class MiniExcelItemWriter<T> : IItemWriter<T>, IAsyncDisposable
{
    private readonly Stream _stream;
    private readonly string _sheetName;
    private readonly MiniExcelWriterOptions _options;

    private readonly List<ReadOnlyMemory<T>> _chunks = new();
    private bool _sheetCreated;
    private bool _disposed;

    /// <summary>
    /// Creates a writer over an xlsx stream. The stream is disposed with the writer.
    /// </summary>
    /// <param name="stream">Target xlsx stream; must be seekable for the sheet rewrite.</param>
    /// <param name="sheetName">Sheet name; MiniExcel rejects an empty name when the sheet is created.</param>
    /// <param name="options">Writer options; defaults to <see cref="MiniExcelWriterOptions"/>.</param>
    public MiniExcelItemWriter(Stream stream, string sheetName, MiniExcelWriterOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);

        _stream = stream;
        _sheetName = sheetName;
        _options = options ?? new MiniExcelWriterOptions();
    }

    /// <summary>Rows kept so far, across every accepted chunk.</summary>
    public int Count { get; private set; }

    /// <inheritdoc />
    public async ValueTask WriteAsync(ReadOnlyMemory<T> items, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (items.Length == 0)
        {
            return;
        }

        _chunks.Add(items);
        Count += items.Length;

        if (!_sheetCreated && _options.CreateSheet)
        {
            _ = await MiniExcel.SaveAsAsync(_stream, EnumerateChunks(), _options.WriteHeader, _sheetName, ExcelType.XLSX, null, null, cancellationToken).ConfigureAwait(false);
            _sheetCreated = true;
            return;
        }

        // Rewriting the sheet needs the stream rewound and truncated before MiniExcel writes.
        if (_stream.CanSeek)
        {
            _stream.Seek(0, SeekOrigin.Begin);
            _stream.SetLength(0);
        }

        _ = await MiniExcel.SaveAsAsync(_stream, EnumerateChunks(), _options.WriteHeader, _sheetName, ExcelType.XLSX, null, null, cancellationToken).ConfigureAwait(false);
    }

    // One lazy enumerable over the accumulated chunks: MiniExcel streams it row by row.
    private IEnumerable<T> EnumerateChunks()
    {
        foreach (ReadOnlyMemory<T> chunk in _chunks)
        {
            for (int i = 0; i < chunk.Length; i++)
            {
                yield return chunk.Span[i];
            }
        }
    }

    /// <summary>Disposes the stream, which closes the xlsx file.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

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

        await _stream.DisposeAsync().ConfigureAwait(false);
        _disposed = true;
        GC.SuppressFinalize(this);
    }
}