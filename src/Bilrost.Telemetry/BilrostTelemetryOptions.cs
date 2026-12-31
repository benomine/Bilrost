namespace Bilrost.Telemetry;

/// <summary>
/// Binding telemetry names shared by the engine, the data layer, the IO modules, and the
/// OpenTelemetry bridges. Kept here so registration depends on names, not on the engine.
/// </summary>
public static class BilrostTelemetryOptions
{
    /// <summary>The engine <see cref="System.Diagnostics.Metrics.Meter"/> and <see cref="System.Diagnostics.ActivitySource"/> name.</summary>
    public const string ActivitySourceName = "Bilrost";

    /// <summary>The engine meter name.</summary>
    public const string MeterName = "Bilrost";

    /// <summary>The data layer activity source name (activity <c>bilrost.db.execute</c>).</summary>
    public const string DataActivitySourceName = "Bilrost.Data";

    /// <summary>The CSV module activity source name.</summary>
    public const string CsvActivitySourceName = "Bilrost.Csv";

    /// <summary>The Excel module activity source name.</summary>
    public const string ExcelActivitySourceName = "Bilrost.Excel";

    /// <summary>The fixed-width module activity source name.</summary>
    public const string FixedWidthActivitySourceName = "Bilrost.FixedWidth";
}