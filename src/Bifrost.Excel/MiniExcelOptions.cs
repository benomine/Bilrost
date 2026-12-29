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
    /// <summary>When true, the first chunk creates the sheet (<c>SaveAsAsync</c>).</summary>
    public bool CreateSheet { get; init; } = true;

    /// <summary>When true, appended chunks overwrite the existing sheet (<c>InsertAsync</c>).</summary>
    public bool Overwrite { get; init; }

    /// <summary>Emitted with the first chunk; appended chunks do not repeat the header.</summary>
    public bool WriteHeader { get; init; } = true;
}