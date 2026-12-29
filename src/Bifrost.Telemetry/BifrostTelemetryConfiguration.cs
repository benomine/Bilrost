using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Bifrost.Telemetry;

/// <summary>
/// Adapter callbacks for Bifrost telemetry. Listeners only capture sources/meters whose
/// names appear in <see cref="ActivitySourceNames"/> and <see cref="MeterNames"/>; a
/// null callback disables that channel.
/// </summary>
public sealed class BifrostTelemetryConfiguration
{
    /// <summary>Activity sources to listen to; defaults to "Bifrost" and "Bifrost.Data".</summary>
    public string[] ActivitySourceNames { get; set; } =
        [BifrostTelemetryOptions.ActivitySourceName, BifrostTelemetryOptions.DataActivitySourceName];

    /// <summary>Meters to listen to; defaults to "Bifrost".</summary>
    public string[] MeterNames { get; set; } = [BifrostTelemetryOptions.MeterName];

    /// <summary>Invoked for every Bifrost activity start.</summary>
    public Action<Activity>? ActivityStartCallback { get; set; }

    /// <summary>Invoked for every Bifrost activity stop.</summary>
    public Action<Activity>? ActivityStopCallback { get; set; }

    /// <summary>Invoked for every long measurement on a Bifrost meter: instrument, raw value, tags span.</summary>
    public Action<Instrument, long, ReadOnlySpan<KeyValuePair<string, object?>>>? LongMeasurementCallback { get; set; }

    /// <summary>Invoked for every double measurement on a Bifrost meter: instrument, raw value, tags span.</summary>
    public Action<Instrument, double, ReadOnlySpan<KeyValuePair<string, object?>>>? DoubleMeasurementCallback { get; set; }
}