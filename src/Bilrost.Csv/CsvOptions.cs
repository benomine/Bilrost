namespace Bilrost.Csv;

using System.Text;

/// <summary>
/// Options for <see cref="SepCsvReader{T}"/>. <see cref="Encoding"/> is applied by wrapping
/// the source stream in a <see cref="StreamReader"/> fed to the parser.
/// </summary>
public sealed class CsvReaderOptions
{
    /// <summary>Initial character buffer length handed to the parser, and the stream reader buffer.</summary>
    public int BufferSize { get; init; } = 64_000;

    /// <summary>When true, the first row is a header and is consumed by the parser, not mapped.</summary>
    public bool HasHeader { get; init; } = true;

    /// <summary>Data rows skipped after the header at the start of the source.</summary>
    public int SkipLines { get; init; }

    /// <summary>Encoding of the source stream; defaults to UTF-8.</summary>
    public Encoding? Encoding { get; init; }
}

/// <summary>
/// Options for <see cref="SepCsvWriter{T}"/>. <see cref="Encoding"/> is applied by wrapping
/// the target stream in a <see cref="StreamWriter"/> fed to the parser.
/// </summary>
public sealed class CsvWriterOptions
{
    /// <summary>When true, a header row is emitted before the first data row.</summary>
    public bool WriteHeader { get; init; } = true;

    /// <summary>Header column names, separated by the writer separator. Written once.</summary>
    public string? Header { get; init; }

    /// <summary>Encoding of the output stream; defaults to UTF-8.</summary>
    public Encoding? Encoding { get; init; }

    /// <summary>Buffer size of the <see cref="StreamWriter"/> feeding the parser.</summary>
    public int BufferSize { get; init; } = 64_000;
}