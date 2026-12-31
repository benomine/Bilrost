using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Bilrost.Telemetry;

/// <summary>
/// Adapter callbacks for Bilrost telemetry. Listeners only capture sources/meters whose
/// names appear in <see cref="ActivitySourceNames"/> and <see cref="MeterNames"/>; a
/// null callback disables that channel.
/// </summary>
public sealed class BilrostTelemetryConfiguration
{
    /// <summary>Activity sources to listen to; defaults to "Bilrost" and "Bilrost.Data".</summary>
    public string[] ActivitySourceNames { get; set; } =
        [BilrostTelemetryOptions.ActivitySourceName, BilrostTelemetryOptions.DataActivitySourceName];

    /// <summary>Meters to listen to; defaults to "Bilrost".</summary>
    public string[] MeterNames { get; set; } = [BilrostTelemetryOptions.MeterName];

    /// <summary>Invoked for every Bilrost activity start.</summary>
    public Action<Activity>? ActivityStartCallback { get; set; }

    /// <summary>Invoked for every Bilrost activity stop.</summary>
    public Action<Activity>? ActivityStopCallback { get; set; }

    /// <summary>Invoked for every long measurement on a Bilrost meter: instrument, raw value, tags span.</summary>
    public Action<Instrument, long, ReadOnlySpan<KeyValuePair<string, object?>>>? LongMeasurementCallback { get; set; }

    /// <summary>Invoked for every double measurement on a Bilrost meter: instrument, raw value, tags span.</summary>
    public Action<Instrument, double, ReadOnlySpan<KeyValuePair<string, object?>>>? DoubleMeasurementCallback { get; set; }
}