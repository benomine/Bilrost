using System.Text;

namespace Bifrost.Items;

/// <summary>
/// Options for <see cref="FlatFileItemReader{T}"/>. Buffers are rented once from
/// <see cref="System.Buffers.ArrayPool{T}"/>, sized by <see cref="BufferSize"/> (in chars).
/// </summary>
public sealed class FlatFileReaderOptions
{
    /// <summary>Rented buffer size, in characters (default 64 000).</summary>
    public int BufferSize { get; init; } = 64_000;

    /// <summary>Field delimiter used by the delimited mappers (default ",").</summary>
    public string Delimiter { get; init; } = ",";

    /// <summary>Number of leading lines treated as header and skipped (default 1).</summary>
    public int SkipHeaderLines { get; init; } = 1;

    /// <summary>When true, the final line of the file is treated as a footer and skipped.</summary>
    public bool SkipFooter { get; init; }

    /// <summary>Text encoding used to decode bytes from the stream (default UTF-8).</summary>
    public Encoding Encoding { get; init; } = Encoding.UTF8;
}

/// <summary>
/// Options for <see cref="FlatFileItemWriter{T}"/>. One stream write per chunk when the
/// chunk fits the rented buffer.
/// </summary>
public sealed class FlatFileWriterOptions
{
    /// <summary>Field delimiter used by extractors (default ",").</summary>
    public string Delimiter { get; init; } = ",";

    /// <summary>Line separator appended after every record (default "\n").</summary>
    public string NewLine { get; init; } = "\n";

    /// <summary>When true, the header lines are written once before the first chunk.</summary>
    public bool WriteHeader { get; init; }

    /// <summary>Text encoding used to encode the char buffer (default UTF-8).</summary>
    public Encoding Encoding { get; init; } = Encoding.UTF8;

    /// <summary>Rented char buffer size, in characters (default 64 000).</summary>
    public int BufferSize { get; init; } = 64_000;

    /// <summary>Header lines written once when <see cref="WriteHeader"/> is true.</summary>
    public string[] HeaderLines { get; init; } = [];
}