using System.Text;

namespace Bilrost.FixedWidth;

public sealed class FixedWidthReaderOptions
{
    /// <summary>
    /// Expected record width in characters. When set (non-zero), the reader reads exactly that many
    /// characters per record, then consumes the line terminator; when 0, the reader splits on line
    /// terminators and uses the column set width as a cap.
    /// </summary>
    public int FixedLineWidth { get; set; }

    /// <summary>Trim leading/trailing spaces as padding. Default true.</summary>
    public bool TrimSpaces { get; set; } = true;

    /// <summary>Trim leading/trailing tabs as padding. Default true.</summary>
    public bool TrimTabs { get; set; } = true;

    /// <summary>Lines to skip before the first record (header lines). Default 0.</summary>
    public int SkipLines { get; set; }

    public Encoding Encoding { get; set; } = new UTF8Encoding(false);

    /// <summary>Read buffer size, in characters (and bytes for the raw read). Default 64 000.</summary>
    public int BufferSize { get; set; } = 64_000;
}

public sealed class FixedWidthWriterOptions
{
    /// <summary>Character used to pad columns to their declared width. Default space.</summary>
    public char PaddingChar { get; set; } = ' ';

    /// <summary>
    /// Drop trailing padding from each record before the line terminator. Default true,
    /// which keeps the output compact.
    /// </summary>
    public bool TrimTrailing { get; set; } = true;

    public string NewLine { get; set; } = "\n";

    /// <summary>Header line written before the first chunk. Null means no header.</summary>
    public string? Header { get; set; }

    public Encoding Encoding { get; set; } = new UTF8Encoding(false);

    /// <summary>Output buffer size, in bytes. Default 64 000.</summary>
    public int BufferSize { get; set; } = 64_000;
}