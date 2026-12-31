namespace Bilrost.Items;

using System.Buffers;

/// <summary>
/// Column-table mapper: one <see cref="Func{T, TResult}"/> per column that receives the
/// field as a <see cref="ReadOnlySpan{T}"/> slice (no intermediate <c>string</c>), plus a
/// row factory that consumes the parsed values as a span. The scratch array of parsed
/// values is rented once and reused, so mapping a record allocates nothing.
/// </summary>
/// <typeparam name="T">The item type produced from one record.</typeparam>
public sealed class DelimitedRecordMapper<T> : IRecordMapper<T>, IDisposable
{
    private readonly Func<ReadOnlySpan<char>, object?>[] _columns;
    private readonly Func<ReadOnlySpan<object?>, T> _rowFactory;
    private readonly IRecordValidator<T>? _validator;
    private readonly char _delimiter;
    private readonly object?[] _scratch;
    private bool _disposed;

    /// <summary>
    /// Creates a mapper over a table of column converters and a row factory.
    /// </summary>
    /// <param name="columnParsers">One converter per column; each gets the raw field span.</param>
    /// <param name="rowFactory">Builds the item from the parsed column values.</param>
    /// <param name="delimiter">Field delimiter (default ',').</param>
    /// <param name="validator">Optional validator; failing records are filtered out.</param>
    public DelimitedRecordMapper(
        IReadOnlyList<Func<ReadOnlySpan<char>, object?>> columnParsers,
        Func<ReadOnlySpan<object?>, T> rowFactory,
        char delimiter = ',',
        IRecordValidator<T>? validator = null)
    {
        ArgumentNullException.ThrowIfNull(columnParsers);
        ArgumentNullException.ThrowIfNull(rowFactory);
        if (columnParsers.Count == 0)
        {
            throw new ArgumentException("At least one column parser is required.", nameof(columnParsers));
        }

        _columns = new Func<ReadOnlySpan<char>, object?>[columnParsers.Count];
        for (int i = 0; i < columnParsers.Count; i++)
        {
            _columns[i] = columnParsers[i];
        }
        _rowFactory = rowFactory;
        _validator = validator;
        _delimiter = delimiter;
        _scratch = ArrayPool<object?>.Shared.Rent(_columns.Length);
    }

    /// <summary>Delimiter used to split fields.</summary>
    public char Delimiter => _delimiter;

    /// <inheritdoc />
    public T Map(ReadOnlySpan<char> record, long line)
    {
        int count = 0;
        var rest = record;
        while (count < _columns.Length)
        {
            int index = rest.IndexOf(_delimiter);
            ReadOnlySpan<char> field;
            if (index >= 0)
            {
                field = rest.Slice(0, index);
                rest = rest.Slice(index + 1);
            }
            else
            {
                field = rest;
            }

            _scratch[count] = _columns[count](field);
            count++;
            if (index < 0)
            {
                break;
            }
        }

        for (int i = count; i < _columns.Length; i++)
        {
            _scratch[i] = null;
        }

        var row = _rowFactory(_scratch.AsSpan(0, _columns.Length));
        if (_validator is not null && !_validator.Validate(row))
        {
            return default!;
        }

        return row;
    }

    /// <summary>Returns the scratch array to the pool.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        ArrayPool<object?>.Shared.Return(_scratch, clearArray: true);
        _disposed = true;
        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// Token mapper with a configurable delimiter, scanning tokens with
/// <see cref="System.MemoryExtensions.IndexOf{T}(ReadOnlySpan{T}, T)"/>. Tokens wrapped in
/// the optional quote character keep embedded delimiters, matching Spring's
/// tokenized-record behaviour. No string is allocated per token.
/// </summary>
/// <typeparam name="T">The item type produced from one record.</typeparam>
public sealed class TokenRecordMapper<T> : IRecordMapper<T>, IDisposable
{
    private readonly Func<ReadOnlySpan<char>, object?>[] _columns;
    private readonly Func<ReadOnlySpan<object?>, T> _rowFactory;
    private readonly IRecordValidator<T>? _validator;
    private readonly char _delimiter;
    private readonly char _quoteChar;
    private readonly object?[] _scratch;
    private bool _disposed;

    /// <summary>
    /// Creates a token mapper over a table of column converters and a row factory.
    /// </summary>
    /// <param name="columnParsers">One converter per token; each gets the raw token span.</param>
    /// <param name="rowFactory">Builds the item from the parsed token values.</param>
    /// <param name="delimiter">Token delimiter (default ',').</param>
    /// <param name="quoteChar">Quote character that shields embedded delimiters; 0 disables quoting.</param>
    /// <param name="validator">Optional validator; failing records are filtered out.</param>
    public TokenRecordMapper(
        IReadOnlyList<Func<ReadOnlySpan<char>, object?>> columnParsers,
        Func<ReadOnlySpan<object?>, T> rowFactory,
        char delimiter = ',',
        char quoteChar = '"',
        IRecordValidator<T>? validator = null)
    {
        ArgumentNullException.ThrowIfNull(columnParsers);
        ArgumentNullException.ThrowIfNull(rowFactory);
        if (columnParsers.Count == 0)
        {
            throw new ArgumentException("At least one column parser is required.", nameof(columnParsers));
        }

        _columns = new Func<ReadOnlySpan<char>, object?>[columnParsers.Count];
        for (int i = 0; i < columnParsers.Count; i++)
        {
            _columns[i] = columnParsers[i];
        }
        _rowFactory = rowFactory;
        _validator = validator;
        _delimiter = delimiter;
        _quoteChar = quoteChar;
        _scratch = ArrayPool<object?>.Shared.Rent(_columns.Length);
    }

    /// <summary>Token delimiter.</summary>
    public char Delimiter => _delimiter;

    /// <summary>Quote character (0 when quoting is disabled).</summary>
    public char QuoteChar => _quoteChar;

    /// <inheritdoc />
    public T Map(ReadOnlySpan<char> record, long line)
    {
        int count = 0;
        var rest = record;
        while (count < _columns.Length)
        {
            int index = FindDelimiter(rest, _delimiter, _quoteChar);
            ReadOnlySpan<char> token;
            if (index >= 0)
            {
                token = rest.Slice(0, index);
                rest = rest.Slice(index + 1);
            }
            else
            {
                token = rest;
            }

            if (_quoteChar != 0 && token.Length >= 2 && token[0] == _quoteChar && token[^1] == _quoteChar)
            {
                token = token.Slice(1, token.Length - 2);
            }

            _scratch[count] = _columns[count](token);
            count++;
            if (index < 0)
            {
                break;
            }
        }

        for (int i = count; i < _columns.Length; i++)
        {
            _scratch[i] = null;
        }

        var row = _rowFactory(_scratch.AsSpan(0, _columns.Length));
        if (_validator is not null && !_validator.Validate(row))
        {
            return default!;
        }

        return row;
    }

    // Quote-aware delimiter scan: single pass over the span, no allocation.
    private static int FindDelimiter(ReadOnlySpan<char> rest, char delimiter, char quoteChar)
    {
        if (quoteChar == 0)
        {
            return rest.IndexOf(delimiter);
        }

        bool quoted = false;
        for (int i = 0; i < rest.Length; i++)
        {
            char c = rest[i];
            if (c == quoteChar)
            {
                quoted = !quoted;
            }
            else if (c == delimiter && !quoted)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Returns the scratch array to the pool.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        ArrayPool<object?>.Shared.Return(_scratch, clearArray: true);
        _disposed = true;
        GC.SuppressFinalize(this);
    }
}