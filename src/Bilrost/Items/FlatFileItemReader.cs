namespace Bilrost.Items;

using System.Buffers;
using System.Text;

/// <summary>
/// Span-first flat file reader. Bytes are read from the stream into a rented
/// <c>byte[]</c> and decoded with a stateful <see cref="Decoder"/>, so a multi-byte
/// sequence split across a buffer boundary is preserved. Lines are sliced out of a rented
/// <c>char[]</c> by scanning for <c>'\n'</c> and trimming a trailing <c>'\r'</c>: no
/// <c>string.Split</c>, no regex, no allocation per line. Header lines are skipped, the
/// final line can be treated as a footer, and the physical line number is persisted in the
/// <see cref="ExecutionContext"/> for restart.
/// <para>
/// The rented arrays are the fields; spans are produced only inside synchronous statements,
/// so no span is ever preserved across an await boundary.
/// </para>
/// </summary>
/// <typeparam name="T">The item type produced by the record mapper.</typeparam>
public sealed class FlatFileItemReader<T> : IItemReader<T>, IDisposable, IAsyncDisposable
{
    /// <summary>ExecutionContext key holding the last consumed physical line number.</summary>
    public const string LineCursorKey = "batch.reader.flatfile.line";

    private const int MaxGrow = 16 * 1024 * 1024;

    private readonly Stream _stream;
    private readonly IRecordMapper<T> _mapper;
    private readonly FlatFileReaderOptions _options;
    private readonly Decoder _decoder;

    private char[] _charArray;
    private byte[] _byteArray;
    private int _charLength;
    private int _position;
    private bool _eof;
    private long _consumedLines;
    private long _resumeToLine;
    private int _headerRemaining;
    private bool _disposed;

    /// <summary>
    /// Creates a reader over a stream. The stream is disposed with the reader.
    /// </summary>
    /// <param name="stream">Source stream (seeking is not required).</param>
    /// <param name="mapper">Record mapper applied to each line span.</param>
    /// <param name="options">Reader options; defaults to <see cref="FlatFileReaderOptions"/>.</param>
    public FlatFileItemReader(Stream stream, IRecordMapper<T> mapper, FlatFileReaderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(mapper);

        _options = options ?? new FlatFileReaderOptions();
        _stream = stream;
        _mapper = mapper;
        int size = Math.Max(_options.BufferSize, 1024);
        _byteArray = ArrayPool<byte>.Shared.Rent(size);
        _charArray = ArrayPool<char>.Shared.Rent(size);
        _decoder = _options.Encoding.GetDecoder();
        _headerRemaining = Math.Max(0, _options.SkipHeaderLines);
    }

    /// <summary>Physical lines consumed so far, header lines included.</summary>
    public long LinesRead => _consumedLines;

    /// <inheritdoc />
    public async ValueTask<T?> ReadAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            if (_eof && _position >= _charLength)
            {
                return default;
            }

            int index = _charArray.AsSpan(_position, _charLength - _position).IndexOf('\n');
            if (index < 0 && !_eof)
            {
                // No complete line in the buffer yet: refill. No span lives across this await.
                await FillAsync(cancellationToken).ConfigureAwait(false);
                continue;
            }

            bool tailAtEof = index < 0;

            // Footer lookahead runs before the line is touched: a refill that yields nothing
            // means the line we are about to read is the last one of the file.
            if (_options.SkipFooter && !tailAtEof)
            {
                int after = _position + index + 1;
                if (after >= _charLength)
                {
                    if (!await FillAsync(cancellationToken).ConfigureAwait(false))
                    {
                        _consumedLines++;
                        return default;   // footer
                    }

                    continue;   // refill compacted the tail to the front: rescan
                }
            }

            var outcome = MapLine(index, tailAtEof, out T? item);
            switch (outcome)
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
    /// Restores the cursor: lines up to the persisted number are consumed without mapping.
    /// </summary>
    public void Restore(ExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Contains(LineCursorKey))
        {
            _resumeToLine = context.GetAsLong(LineCursorKey);
            _consumedLines = 0;
        }
    }

    /// <summary>Persists the last consumed physical line number.</summary>
    public void Save(ExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Put(LineCursorKey, _consumedLines);
    }

    // Synchronous section: the line span is created and mapped entirely inside this
    // non-async function, so it never reaches an async boundary.
    private Outcome MapLine(int index, bool tailAtEof, out T? item)
    {
        int length = index >= 0 ? index : _charLength - _position;
        var line = _charArray.AsSpan(_position, length);
        if (line.EndsWith('\r'))
        {
            line = line.Slice(0, line.Length - 1);   // CRLF: the CR stays out of the record
        }

        _position += length + (index >= 0 ? 1 : 0);
        _consumedLines++;
        item = default;

        if (_consumedLines <= _resumeToLine)
        {
            // Replay: the skipped lines are physical lines already read, header lines included.
            if (_headerRemaining > 0)
            {
                _headerRemaining--;
            }

            return Outcome.Skip;
        }

        if (_headerRemaining > 0)
        {
            _headerRemaining--;
            return Outcome.Skip;
        }

        if (tailAtEof && _options.SkipFooter)
        {
            return Outcome.End;
        }

        var mapped = _mapper.Map(line, _consumedLines);
        if (mapped is null)
        {
            return tailAtEof ? Outcome.End : Outcome.Skip;
        }

        item = mapped;
        return Outcome.Item;
    }

    // Compacts the unconsumed tail to the front of the char buffer, then reads bytes and
    // decodes them. The read size is bounded by the free char space, so the decoder can
    // never overflow the rented buffer (chars produced <= bytes read).
    private async ValueTask<bool> FillAsync(CancellationToken cancellationToken)
    {
        int tail = _charLength - _position;
        if (tail > 0)
        {
            _charArray.AsSpan(_position, tail).CopyTo(_charArray.AsSpan(0, tail));
        }

        _position = 0;
        _charLength = tail;

        int room = _charArray.Length - tail;
        if (room <= 0)
        {
            Grow();
            room = _charArray.Length - _charLength;
        }

        int read = Math.Min(_byteArray.Length, room);
        int bytes = await _stream.ReadAsync(_byteArray.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        if (bytes == 0)
        {
            _eof = true;
            return false;
        }

        _charLength += _decoder.GetChars(_byteArray.AsSpan(0, bytes), _charArray.AsSpan(_charLength), flush: false);
        return true;
    }

    // A record longer than the current buffer doubles the rented arrays.
    private void Grow()
    {
        int next = _charArray.Length * 2;
        if (next > MaxGrow)
        {
            throw new InvalidOperationException($"Record exceeds the maximum line length of {MaxGrow} characters.");
        }

        var chars = ArrayPool<char>.Shared.Rent(next);
        _charArray.AsSpan(0, _charLength).CopyTo(chars.AsSpan());
        ArrayPool<char>.Shared.Return(_charArray);
        _charArray = chars;

        if (_byteArray.Length < next)
        {
            var bytes = ArrayPool<byte>.Shared.Rent(next);
            ArrayPool<byte>.Shared.Return(_byteArray);
            _byteArray = bytes;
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

    private enum Outcome
    {
        Item,
        Skip,
        End,
    }
}