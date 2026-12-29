namespace Bifrost.Excel;

using Bifrost;

using MiniExcelLibs;

/// <summary>
/// Excel (xlsx) writer built on MiniExcel. The whole chunk is written in one MiniExcel pass:
/// the first chunk creates the sheet with <c>SaveAsAsync</c> (header emitted once), later
/// chunks are appended with <c>InsertAsync</c>. No rows are buffered by hand.
/// </summary>
/// <typeparam name="T">The item type to write.</typeparam>
public sealed class MiniExcelItemWriter<T> : IItemWriter<T>, IAsyncDisposable
{
    private readonly Stream _stream;
    private readonly string _sheetName;
    private readonly MiniExcelWriterOptions _options;

    private bool _sheetCreated;
    private bool _disposed;

    /// <summary>
    /// Creates a writer over an xlsx stream. The stream is disposed with the writer.
    /// </summary>
    /// <param name="stream">Target xlsx stream.</param>
    /// <param name="sheetName">Sheet name; empty string uses MiniExcel's default sheet.</param>
    /// <param name="options">Writer options; defaults to <see cref="MiniExcelWriterOptions"/>.</param>
    public MiniExcelItemWriter(Stream stream, string sheetName, MiniExcelWriterOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);

        _stream = stream;
        _sheetName = sheetName;
        _options = options ?? new MiniExcelWriterOptions();
    }

    /// <inheritdoc />
    public async ValueTask WriteAsync(ReadOnlyMemory<T> items, CancellationToken cancellationToken)
    {
        if (items.Length == 0)
        {
            return;
        }

        // MiniExcel takes object value: one chunk copy, not a per-item allocation.
        object chunk = items.ToArray();
        if (!_sheetCreated && _options.CreateSheet)
        {
            _ = await MiniExcel.SaveAsAsync(_stream, chunk, _options.WriteHeader, _sheetName, ExcelType.XLSX, null, null, cancellationToken).ConfigureAwait(false);
            _sheetCreated = true;
        }
        else
        {
            _ = await MiniExcel.InsertAsync(_stream, chunk, _sheetName, ExcelType.XLSX, null, false, _options.Overwrite, null, cancellationToken).ConfigureAwait(false);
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