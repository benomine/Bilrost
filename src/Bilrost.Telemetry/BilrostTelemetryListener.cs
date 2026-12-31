using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Options;

namespace Bilrost.Telemetry;

/// <summary>
/// Owns the BCL <see cref="ActivityListener"/> and <see cref="MeterListener"/> that
/// capture Bilrost activities and measurements and forward them to the configured
/// callbacks. Registered as a singleton so the listeners live for the application
/// lifetime; disposal detaches them.
/// </summary>
public sealed class BilrostTelemetryListener : IDisposable
{
    private readonly ActivityListener _activityListener;
    private readonly MeterListener _meterListener;

    /// <summary>Attaches the listeners built from <paramref name="options"/>.</summary>
    public BilrostTelemetryListener(IOptions<BilrostTelemetryConfiguration> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var config = options.Value;
        var sourceNames = config.ActivitySourceNames;
        var meterNames = config.MeterNames;

        _activityListener = new ActivityListener
        {
            ShouldListenTo = source => Contains(sourceNames, source.Name),
            Sample = (ref creationOptions) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStarted = activity => config.ActivityStartCallback?.Invoke(activity),
            ActivityStopped = activity => config.ActivityStopCallback?.Invoke(activity),
        };
        ActivitySource.AddActivityListener(_activityListener);

        _meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (Contains(meterNames, instrument.Meter.Name))
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        _meterListener.SetMeasurementEventCallback<long>(
            (Instrument instrument, long value, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? state) =>
                config.LongMeasurementCallback?.Invoke(instrument, value, tags));
        _meterListener.SetMeasurementEventCallback<double>(
            (Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? state) =>
                config.DoubleMeasurementCallback?.Invoke(instrument, value, tags));
        _meterListener.Start();
    }

    /// <summary>Detaches the activity and meter listeners.</summary>
    public void Dispose()
    {
        _activityListener.Dispose();
        _meterListener.Dispose();
    }

    private static bool Contains(string[] names, string name)
    {
        for (int i = 0; i < names.Length; i++)
        {
            if (string.Equals(names[i], name, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}