namespace Bifrost.FixedWidth;

/// <summary>
/// One fixed-width column: a zero-based <see cref="Start"/> offset and a <see cref="Length"/>.
/// Leading/trailing padding is made of spaces and tabs; numeric columns can be zero-padded.
/// </summary>
public sealed class FixedWidthColumn
{
    public FixedWidthColumn(int start, int length, bool trimLeading = true, bool trimTrailing = true, bool padWithZeros = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);

        Start = start;
        Length = length;
        TrimLeading = trimLeading;
        TrimTrailing = trimTrailing;
        PadWithZeros = padWithZeros;
    }

    public int Start { get; }
    public int Length { get; }
    public bool TrimLeading { get; }
    public bool TrimTrailing { get; }
    public bool PadWithZeros { get; }

    public int End => Start + Length;
}

/// <summary>An ordered, non-overlapping set of <see cref="FixedWidthColumn"/>.</summary>
public sealed class FixedWidthColumnSet : IReadOnlyList<FixedWidthColumn>
{
    private readonly FixedWidthColumn[] _columns;

    public FixedWidthColumnSet(IReadOnlyList<FixedWidthColumn> columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        if (columns.Count == 0)
        {
            throw new ArgumentException("At least one column is required.", nameof(columns));
        }

        var sorted = new FixedWidthColumn[columns.Count];
        for (int i = 0; i < columns.Count; i++)
        {
            sorted[i] = columns[i];
        }

        Array.Sort(sorted, static (a, b) => a.Start.CompareTo(b.Start));

        int end = 0;
        for (int i = 0; i < sorted.Length; i++)
        {
            var c = sorted[i];
            if (c.Start < end)
            {
                throw new ArgumentException($"Column {i} at {c.Start} overlaps the previous column ending at {end}.", nameof(columns));
            }

            end = c.End;
        }

        _columns = sorted;
        TotalWidth = end;
    }

    /// <summary>Width in characters of one record line (max column end).</summary>
    public int TotalWidth { get; }

    public int Count => _columns.Length;

    public FixedWidthColumn this[int index] => _columns[index];

    public IEnumerator<FixedWidthColumn> GetEnumerator()
    {
        for (int i = 0; i < _columns.Length; i++)
        {
            yield return _columns[i];
        }
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>
/// View over one record line inside a character buffer. Field slices are spans over the buffer,
/// so reading a field allocates nothing. Padding (spaces and tabs) is trimmed per column flags.
/// </summary>
public readonly struct FixedWidthLine
{
    private readonly char[] _line;
    private readonly int _start;
    private readonly int _length;
    private readonly FixedWidthColumnSet _columns;
    private readonly bool _trimSpaces;
    private readonly bool _trimTabs;

    public FixedWidthLine(char[] line, int start, int length, FixedWidthColumnSet columns, bool trimSpaces, bool trimTabs)
    {
        _line = line;
        _start = start;
        _length = length;
        _columns = columns;
        _trimSpaces = trimSpaces;
        _trimTabs = trimTabs;
    }

    public int FieldCount => _columns.Count;

    /// <summary>The raw record line.</summary>
    public ReadOnlySpan<char> Raw => new(_line, _start, _length);

    public ReadOnlySpan<char> GetField(int index)
    {
        var column = _columns[index];
        int lineEnd = _start + _length;
        int fieldStart = Math.Min(_start + column.Start, lineEnd);
        int fieldLength = Math.Min(column.Length, lineEnd - fieldStart);
        var field = new Span<char>(_line, fieldStart, fieldLength);

        if (column.TrimLeading)
        {
            field = TrimStart(field);
        }

        if (column.TrimTrailing)
        {
            field = TrimEnd(field);
        }

        return field;
    }

    public string GetString(int index) => GetField(index).ToString();

    private static Span<char> TrimStart(Span<char> field)
    {
        int i = 0;
        while (i < field.Length)
        {
            if (!IsPadding(field[i]))
            {
                break;
            }

            i++;
        }

        return field[i..];
    }

    private static Span<char> TrimEnd(Span<char> field)
    {
        int i = field.Length;
        while (i > 0)
        {
            if (!IsPadding(field[i - 1]))
            {
                break;
            }

            i--;
        }

        return field[..i];
    }

    private static bool IsPadding(char c) => c == ' ' || c == '\t';
}

/// <summary>Maps one record line (span over the read buffer) to an item. Return null to filter the line out.</summary>
public delegate T FixedWidthLineMapper<T>(ReadOnlySpan<char> line);

/// <summary>
/// Renders one item into a fixed-width line buffer that has already been padded with the
/// padding character; the writer fills the columns it cares about.
/// </summary>
public delegate void FixedWidthLineWriter<T>(Span<char> line, T item);