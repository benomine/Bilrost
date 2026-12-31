using System.Buffers;
using System.Text;

namespace Bifrost.FixedWidth;

/// <summary>
/// Fixed-width flat file reader. Reads records by slicing a pooled character buffer at the
/// column offsets — no <c>string.Split</c>, no regex, no per-line allocation. The physical line
/// number is persisted in the <see cref="ExecutionContext"/> so a restarted step resumes exactly
/// where it stopped.
/// </summary>
public sealed class FixedWidthItemReader<T> : IItemReader<T>, IDisposable
{
    public const string CursorKey = "batch.fixedwidth.reader.lines";

    private readonly Stream _stream;
    private readonly FixedWidthColumnSet _columns;
    private readonly Func<FixedWidthLine, T> _mapLine;
    private readonly FixedWidthReaderOptions _options;
    private readonly Encoding _encoding;
    private char[] _chars;
    private byte[] _bytes;
    private int _filled;
    private int _consumed;
    private long _lines;
    private long _skipLines;
    private bool _eof;

    public FixedWidthItemReader(Stream stream, FixedWidthColumnSet columns, Func<FixedWidthLine, T> mapper, FixedWidthReaderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(mapper);

        _options = options ?? new FixedWidthReaderOptions();
        if (_options.BufferSize <= 0)
        {
            throw new ArgumentException("Buffer size must be positive.", nameof(options));
        }

        int width = _options.FixedLineWidth > 0 ? _options.FixedLineWidth : columns.TotalWidth;
        if (_options.BufferSize <= width)
        {
            throw new ArgumentException($"Buffer size {options!.BufferSize} must exceed record width {width}.", nameof(options));
        }

        _stream = stream;
        _columns = columns;
        _mapLine = mapper;
        _encoding = _options.Encoding;
        _chars = ArrayPool<char>.Shared.Rent(_options.BufferSize);
        _bytes = ArrayPool<byte>.Shared.Rent(_options.Encoding.GetMaxByteCount(_options.BufferSize));
        _skipLines = _options.SkipLines;
    }

    /// <summary>Variant where the mapper receives the raw record line as a span.</summary>
    public FixedWidthItemReader(Stream stream, FixedWidthColumnSet columns, FixedWidthLineMapper<T> mapper, FixedWidthReaderOptions? options = null)
        : this(stream, columns, (Func<FixedWidthLine, T>)(line => mapper(line.Raw)), options)
    {
    }

    public ValueTask<T?> ReadAsync(CancellationToken cancellationToken) => ReadCoreAsync(cancellationToken);

    private async ValueTask<T?> ReadCoreAsync(CancellationToken cancellationToken)
    {
        int width = _options.FixedLineWidth > 0 ? _options.FixedLineWidth : _columns.TotalWidth;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!await EnsureAvailableAsync(width, cancellationToken).ConfigureAwait(false))
            {
                return default(T);
            }

            var line = new FixedWidthLine(_chars, _consumed, width, _columns, _options.TrimSpaces, _options.TrimTabs);
            _consumed += width;
            await ConsumeLineEndAsync(cancellationToken).ConfigureAwait(false);

            _lines++;
            if (_lines <= _skipLines)
            {
                continue;
            }

            return _mapLine(line);
        }
    }

    private async ValueTask ConsumeLineEndAsync(CancellationToken cancellationToken)
    {
        if (!await EnsureAvailableAsync(1, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        if (_chars[_consumed] == '\r')
        {
            _consumed++;
            if (await EnsureAvailableAsync(1, cancellationToken).ConfigureAwait(false) && _chars[_consumed] == '\n')
            {
                _consumed++;
            }
        }
        else if (_chars[_consumed] == '\n')
        {
            _consumed++;
        }
    }

    /// <summary>Ensures at least <paramref name="needed"/> decoded characters are readable.</summary>
    private async ValueTask<bool> EnsureAvailableAsync(int needed, CancellationToken cancellationToken)
    {
        while (_filled - _consumed < needed)
        {
            if (_eof)
            {
                return false;
            }

            int remaining = _filled - _consumed;
            if (_consumed > 0)
            {
                _chars.AsSpan(_consumed, remaining).CopyTo(_chars);
                _consumed = 0;
                _filled = remaining;
            }

            int freeChars = _chars.Length - _filled;
            int bytesRead = await _stream.ReadAsync(_bytes.AsMemory(0, freeChars), cancellationToken).ConfigureAwait(false);
            if (bytesRead == 0)
            {
                _eof = true;
                continue;
            }

            _filled += _encoding.GetChars(_bytes.AsSpan(0, bytesRead), _chars.AsSpan(_filled));
        }

        return true;
    }

    /// <summary>Restores the physical line cursor from a step execution context.</summary>
    public void Restore(ExecutionContext context)
    {
        if (context.Contains(CursorKey))
        {
            long resumed = context.GetAsLong(CursorKey);
            if (resumed > _skipLines)
            {
                _skipLines = resumed;
            }
        }
    }

    public void Save(ExecutionContext context) => context.Put(CursorKey, _lines);

    /// <summary>Number of physical lines consumed (headers included).</summary>
    public long Lines => _lines;

    public void Dispose()
    {
        ArrayPool<char>.Shared.Return(_chars);
        ArrayPool<byte>.Shared.Return(_bytes);
        _chars = null!;
        _bytes = null!;
        _stream.Dispose();
    }
}