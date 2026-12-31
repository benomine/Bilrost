namespace Bifrost.Csv;

using nietras.SeparatedValues;

/// <summary>
/// One CSV row being built, handed to a row writer. It is a <c>ref struct</c> (required by
/// the span-only columns), so it can only be used inside synchronous code and never stored in
/// a field; callers see no CSV library type.
/// </summary>
public readonly ref struct CsvWriterRow
{
    private readonly SepWriter.Row _row;

    internal CsvWriterRow(SepWriter.Row row)
    {
        _row = row;
    }

    /// <summary>Writes a column from a span.</summary>
    public void Set(int index, ReadOnlySpan<char> value) => _row[index].Set(value);

    /// <summary>Writes a column from a string.</summary>
    public void Set(int index, string value) => _row[index].Set(value.AsSpan());

    /// <summary>Formats a value into a column.</summary>
    public void Format<T>(int index, T value) where T : ISpanFormattable => _row[index].Format(value);

    /// <summary>Formats a value into a column with a format string.</summary>
    public void Format<T>(int index, T value, string format) where T : ISpanFormattable => _row[index].Format(value, format.AsSpan());

    /// <summary>Flushes this row to the writer; called by the writer after the row action.</summary>
    public void Dispose() => _row.Dispose();
}