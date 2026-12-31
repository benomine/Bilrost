namespace Bifrost.Excel;

/// <summary>
/// Options for <see cref="MiniExcelItemReader{T}"/>.
/// </summary>
public sealed class MiniExcelReaderOptions
{
    /// <summary>When true, the first row of the sheet is the title row consumed by MiniExcel.</summary>
    public bool HasTitle { get; init; } = true;

    /// <summary>Data rows skipped at the start of the sheet.</summary>
    public int SkipRows { get; init; }
}

/// <summary>
/// Options for <see cref="MiniExcelItemWriter{T}"/>.
/// </summary>
public sealed class MiniExcelWriterOptions
{
    /// <summary>When true, the first chunk creates the sheet (<c>SaveAsAsync</c>). When false, the writer only appends to an existing sheet.</summary>
    public bool CreateSheet { get; init; } = true;

    /// <summary>
    /// Reserved for the append path: MiniExcel throws "Sheet already exists" when the sheet is
    /// present and this flag is false. The writer rewrites the sheet, so this flag has no effect.
    /// </summary>
    public bool Overwrite { get; init; }

    /// <summary>Emitted as the first row of every sheet rewrite.</summary>
    public bool WriteHeader { get; init; } = true;
}