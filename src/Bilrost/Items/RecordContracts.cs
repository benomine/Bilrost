namespace Bilrost.Items;

/// <summary>
/// Maps one raw record (a slice of the pooled read buffer) to a typed item.
/// The span is only valid for the duration of the call: the reader reuses the buffer
/// on the next refill, so implementations must consume the slice immediately.
/// Returning <c>null</c> for a reference-type <typeparamref name="T"/> filters the
/// record out (the reader continues with the next line).
/// </summary>
/// <typeparam name="T">The item type produced from one record.</typeparam>
public interface IRecordMapper<T>
{
    /// <summary>Maps one record line. <paramref name="line"/> is the 1-based line number in the file.</summary>
    T Map(ReadOnlySpan<char> record, long line);
}

/// <summary>
/// Validates a mapped item. Returning <c>false</c> filters the item out of the chunk.
/// </summary>
/// <typeparam name="T">The item type to validate.</typeparam>
public interface IRecordValidator<T>
{
    /// <summary>Returns true when <paramref name="record"/> is acceptable.</summary>
    bool Validate(T record);
}

/// <summary>
/// Writes one item into a slice of the pooled write buffer. The extractor owns the
/// field separator; the writer appends the configured line separator after each item.
/// </summary>
/// <typeparam name="T">The item type to extract.</typeparam>
public interface IRecordExtractor<T>
{
    /// <summary>
    /// Writes the record text for <paramref name="item"/> into <paramref name="destination"/>.
    /// <paramref name="charsWritten"/> reports how many characters were produced.
    /// </summary>
    void Extract(T item, Span<char> destination, out int charsWritten);
}