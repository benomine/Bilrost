namespace Bifrost.Telemetry;

/// <summary>
/// Binding telemetry names shared by the engine, the data layer, the IO modules, and the
/// OpenTelemetry bridges. Kept here so registration depends on names, not on the engine.
/// </summary>
public static class BifrostTelemetryOptions
{
    /// <summary>The engine <see cref="System.Diagnostics.Metrics.Meter"/> and <see cref="System.Diagnostics.ActivitySource"/> name.</summary>
    public const string ActivitySourceName = "Bifrost";

    /// <summary>The engine meter name.</summary>
    public const string MeterName = "Bifrost";

    /// <summary>The data layer activity source name (activity <c>bifrost.db.execute</c>).</summary>
    public const string DataActivitySourceName = "Bifrost.Data";

    /// <summary>The CSV module activity source name.</summary>
    public const string CsvActivitySourceName = "Bifrost.Csv";

    /// <summary>The Excel module activity source name.</summary>
    public const string ExcelActivitySourceName = "Bifrost.Excel";

    /// <summary>The fixed-width module activity source name.</summary>
    public const string FixedWidthActivitySourceName = "Bifrost.FixedWidth";
}