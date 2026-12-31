using System.Buffers;
using System.Text;

namespace Bifrost.FixedWidth;

/// <summary>
/// Fixed-width flat file writer. The whole chunk is rendered into one pooled byte buffer and
/// flushed with a single stream write per chunk. Padding is made of spaces and tabs; columns
/// flagged <see cref="FixedWidthColumn.PadWithZeros"/> get zero-filled on the left.
/// </summary>
public sealed class FixedWidthItemWriter<T> : IItemWriter<T>, IDisposable
{
    private readonly Stream _stream;
    private readonly FixedWidthColumnSet _columns;
    private readonly FixedWidthLineWriter<T> _write;
    private readonly FixedWidthWriterOptions _options;
    private readonly Encoding _encoding;
    private readonly char[] _line;
    private readonly byte[] _newLineBytes;
    private readonly byte[]? _headerBytes;
    private bool _headerWritten;

    public FixedWidthItemWriter(Stream stream, FixedWidthColumnSet columns, FixedWidthLineWriter<T> write, FixedWidthWriterOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(write);

        _options = options ?? new FixedWidthWriterOptions();
        _stream = stream;
        _columns = columns;
        _write = write;
        _encoding = _options.Encoding;
        _line = new char[columns.TotalWidth];
        _newLineBytes = _options.Encoding.GetBytes(_options.NewLine);
        if (_options.Header is not null)
        {
            byte[] headerChars = _options.Encoding.GetBytes(_options.Header);
            _headerBytes = new byte[headerChars.Length + _newLineBytes.Length];
            headerChars.CopyTo(_headerBytes, 0);
            _newLineBytes.CopyTo(_headerBytes, headerChars.Length);
        }
    }

    public async ValueTask WriteAsync(ReadOnlyMemory<T> items, CancellationToken cancellationToken)
    {
        int width = _columns.TotalWidth;
        int perLineMax = _options.Encoding.GetMaxByteCount(width) + _newLineBytes.Length;
        int headerLength = _headerWritten || _headerBytes is null ? 0 : _headerBytes.Length;
        int total = items.Length * perLineMax + headerLength;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(total);
        int position = 0;

        if (headerLength > 0)
        {
            _headerBytes!.CopyTo(buffer.AsSpan(position));
            position += headerLength;
            _headerWritten = true;
        }

        var span = items.Span;
        for (int i = 0; i < span.Length; i++)
        {
            var line = _line.AsSpan();
            line.Fill(_options.PaddingChar);
            _write(line, span[i]);

            if (span.Length > 0)
            {
                ApplyZeroPadding(line);
            }

            int length = width;
            if (_options.TrimTrailing)
            {
                while (length > 0 && IsPadding(line[length - 1]))
                {
                    length--;
                }
            }

            position += _encoding.GetBytes(_line.AsSpan(0, length), buffer.AsSpan(position));
            _newLineBytes.CopyTo(buffer.AsSpan(position));
            position += _newLineBytes.Length;
        }

        await _stream.WriteAsync(buffer.AsMemory(0, position), cancellationToken).ConfigureAwait(false);
        ArrayPool<byte>.Shared.Return(buffer);
    }

    private void ApplyZeroPadding(Span<char> line)
    {
        for (int c = 0; c < _columns.Count; c++)
        {
            var column = _columns[c];
            if (!column.PadWithZeros)
            {
                continue;
            }

            int end = Math.Min(column.End, line.Length);
            for (int i = column.Start; i < end; i++)
            {
                if (!IsPadding(line[i]))
                {
                    break;
                }

                line[i] = '0';
            }
        }
    }

    private bool IsPadding(char c) => c == _options.PaddingChar || c == '\t';

    public void Dispose()
    {
        _stream.Dispose();
    }
}