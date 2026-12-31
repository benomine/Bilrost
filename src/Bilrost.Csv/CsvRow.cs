namespace Bilrost.Csv;

using nietras.SeparatedValues;

/// <summary>
/// One CSV row handed to a row mapper. It is a <c>ref struct</c> (required by the span-only
/// columns), so it can only be used inside synchronous code and never stored in a field;
/// callers see no CSV library type.
/// </summary>
public readonly ref struct CsvRow
{
    private readonly SepReader.Row _row;

    internal CsvRow(SepReader.Row row)
    {
        _row = row;
    }

    /// <summary>Number of columns in this row.</summary>
    public int ColCount => _row.ColCount;

    /// <summary>1-based physical line number where this row starts (cursor key source).</summary>
    public int LineNumberFrom => _row.LineNumberFrom;

    /// <summary>Column value as a span, no allocation.</summary>
    public ReadOnlySpan<char> this[int index] => _row[index].Span;

    /// <summary>Column value as a string (allocates).</summary>
    public string GetString(int index) => _row[index].ToString();

    /// <summary>Parses a column to the target type (invariant culture).</summary>
    public T Parse<T>(int index) where T : ISpanParsable<T> => _row[index].Parse<T>();

    /// <summary>Parses a column, returns false when the value is not of the target type.</summary>
    public bool TryParse<T>(int index, out T value) where T : ISpanParsable<T> => _row[index].TryParse(out value);
}