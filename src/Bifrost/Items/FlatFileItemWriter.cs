namespace Bifrost.Items;

using System.Buffers;
using System.Text;

/// <summary>
/// Span-first flat file writer. The whole chunk is rendered from <c>items.Span</c> into a
/// rented <c>char[]</c> through <see cref="IRecordExtractor{T}"/>, encoded with a stateful
/// <see cref="Encoder"/> into a rented <c>byte[]</c>, and handed to the stream in one
/// <c>WriteAsync(ReadOnlySpan&lt;byte&gt;)</c> per chunk. The header is written once before
/// the first chunk and the line separator is configurable.
/// <para>
/// The rented arrays are the fields; spans appear only inside synchronous statements, so no
/// span is ever preserved across an await boundary.
/// </para>
/// </summary>
/// <typeparam name="T">The item type to write.</typeparam>
public sealed class FlatFileItemWriter<T> : IItemWriter<T>, IDisposable, IAsyncDisposable
{
    private readonly Stream _stream;
    private readonly IRecordExtractor<T> _extractor;
    private readonly FlatFileWriterOptions _options;
    private readonly Encoder _encoder;
    private readonly int _maxBytesPerChar;
    private readonly char[] _newLine;

    private char[] _charArray;
    private byte[] _byteArray;
    private int _charCount;
    private int _recordRoom = 64;
    private readonly int _newLineLength;
    private bool _headerWritten;
    private bool _disposed;

    /// <summary>
    /// Creates a writer over a stream. The stream is disposed with the writer.
    /// </summary>
    /// <param name="stream">Target stream.</param>
    /// <param name="extractor">Writes one item into a char slice.</param>
    /// <param name="options">Writer options; defaults to <see cref="FlatFileWriterOptions"/>.</param>
    public FlatFileItemWriter(Stream stream, IRecordExtractor<T> extractor, FlatFileWriterOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(extractor);

        _options = options ?? new FlatFileWriterOptions();
        _stream = stream;
        _extractor = extractor;
        int size = Math.Max(_options.BufferSize, 1024);
        _maxBytesPerChar = _options.Encoding.GetMaxByteCount(1);
        _charArray = ArrayPool<char>.Shared.Rent(size);
        _byteArray = ArrayPool<byte>.Shared.Rent(size * _maxBytesPerChar);
        _encoder = _options.Encoding.GetEncoder();
        _newLine = _options.NewLine.ToCharArray();
        _newLineLength = _newLine.Length;
    }

    /// <inheritdoc />
    public async ValueTask WriteAsync(ReadOnlyMemory<T> items, CancellationToken cancellationToken)
    {
        if (!_headerWritten && _options.WriteHeader)
        {
            var header = _options.HeaderLines;
            for (int i = 0; i < header.Length; i++)
            {
                await AppendLineAsync(header[i], cancellationToken).ConfigureAwait(false);
                await FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            _headerWritten = true;
        }

        for (int i = 0; i < items.Length; i++)
        {
            // Room for one record plus its separator; flushing the accumulated characters
            // first keeps the stream write as large as the buffer allows.
            if (_charCount + _newLineLength + _recordRoom > _charArray.Length)
            {
                await FlushAsync(cancellationToken).ConfigureAwait(false);
                EnsureRecordRoom();
            }

            // Synchronous statement: the record is rendered into the char buffer here.
            _extractor.Extract(
                items.Span[i],
                _charArray.AsSpan(_charCount, _charArray.Length - _charCount - _newLineLength),
                out int written);
            _charCount += written;
            if (written > _recordRoom)
            {
                _recordRoom = written + 16;
            }

            if (_charCount + _newLineLength > _charArray.Length)
            {
                // Very long record: flush it, then append the separator.
                await FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            _newLine.AsSpan().CopyTo(_charArray.AsSpan(_charCount));
            _charCount += _newLineLength;
        }

        // One stream write for the whole chunk.
        await FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Flushes buffered characters with the encoder in flush mode, completing any partial
    /// multi-byte sequence. Call once the last chunk has been written.
    /// </summary>
    public async ValueTask FinishAsync(CancellationToken cancellationToken)
    {
        if (_charCount > 0)
        {
            int bytes = _encoder.GetBytes(_charArray.AsSpan(0, _charCount), _byteArray, flush: true);
            _charCount = 0;
            if (bytes > 0)
            {
                await _stream.WriteAsync(_byteArray.AsMemory(0, bytes), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async ValueTask AppendLineAsync(string text, CancellationToken cancellationToken)
    {
        int offset = 0;
        while (offset < text.Length)
        {
            int space = _charArray.Length - _charCount;
            if (space <= 0)
            {
                await FlushAsync(cancellationToken).ConfigureAwait(false);
                space = _charArray.Length - _charCount;
            }

            int take = Math.Min(space, text.Length - offset);
            text.AsSpan(offset, take).CopyTo(_charArray.AsSpan(_charCount));
            _charCount += take;
            offset += take;
        }

        if (_charCount + _newLineLength > _charArray.Length)
        {
            await FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        _newLine.AsSpan().CopyTo(_charArray.AsSpan(_charCount));
        _charCount += _newLineLength;
    }

    private void EnsureRecordRoom()
    {
        int needed = _recordRoom + _newLineLength + 1;
        int capacity = _charArray.Length;
        while (capacity < needed)
        {
            long doubled = (long)capacity * 2;
            if (doubled > 16 * 1024 * 1024)
            {
                throw new InvalidOperationException($"Record exceeds the maximum buffer size of {16 * 1024 * 1024} characters.");
            }

            capacity = (int)doubled;
        }

        if (capacity > _charArray.Length)
        {
            var chars = ArrayPool<char>.Shared.Rent(capacity);
            ArrayPool<char>.Shared.Return(_charArray);
            _charArray = chars;
            var bytes = ArrayPool<byte>.Shared.Rent(capacity * _maxBytesPerChar);
            ArrayPool<byte>.Shared.Return(_byteArray);
            _byteArray = bytes;
        }
    }

    // Encodes the accumulated characters and writes them in one call. The byte buffer is
    // sized for the worst-case byte count of the char buffer, so GetBytes consumes every
    // character when flush is false.
    private async ValueTask FlushAsync(CancellationToken cancellationToken)
    {
        if (_charCount == 0)
        {
            return;
        }

        int bytes = _encoder.GetBytes(_charArray.AsSpan(0, _charCount), _byteArray, flush: false);
        _charCount = 0;
        if (bytes > 0)
        {
            await _stream.WriteAsync(_byteArray.AsMemory(0, bytes), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Returns the pooled buffers and disposes the stream.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        ArrayPool<char>.Shared.Return(_charArray);
        ArrayPool<byte>.Shared.Return(_byteArray);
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

        ArrayPool<char>.Shared.Return(_charArray);
        ArrayPool<byte>.Shared.Return(_byteArray);
        await _stream.DisposeAsync().ConfigureAwait(false);
        _disposed = true;
        GC.SuppressFinalize(this);
    }
}