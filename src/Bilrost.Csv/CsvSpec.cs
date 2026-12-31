namespace Bifrost.Csv;

using System.Globalization;

/// <summary>
/// Separator and culture for the CSV modules. This type is implementation-neutral: it carries
/// no CSV library type, so callers never see the underlying parser's settings.
/// </summary>
public sealed class CsvSpec
{
    /// <summary>Column separator character.</summary>
    public char Separator { get; init; } = ',';

    /// <summary>Culture used to parse and format numbers, dates and enums.</summary>
    public CultureInfo Culture { get; init; } = CultureInfo.InvariantCulture;
}