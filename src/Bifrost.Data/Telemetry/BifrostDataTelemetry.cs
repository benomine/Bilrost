using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Bifrost.Data;

/// <summary>
/// Minimal, listener-aware observability for the data layer, built only on the base class library:
/// an <see cref="ActivitySource"/> named <c>Bifrost.Data</c> publishing the activity
/// <c>bifrost.db.execute</c> (tags <c>bifrost.schema</c>, <c>bifrost.table</c>,
/// <c>bifrost.operation</c>) and a <see cref="Meter"/> named <c>Bifrost.Data</c> with the
/// instruments <c>bifrost.db.rows</c> (row counter) and <c>bifrost.db.duration</c>
/// (histogram in seconds). No OpenTelemetry package is referenced here; the
/// <c>Bifrost.Telemetry</c> module attaches these to OpenTelemetry later.
/// When no activity listener is attached, <see cref="Start"/> allocates nothing.
/// </summary>
public static class BifrostDataTelemetry
{
    private const string InstrumentName = "Bifrost.Data";

    /// <summary>Version reported by the activity source and the meter.</summary>
    public const string InstrumentationVersion = "1.0.0";

    /// <summary>Name of the statement activity: <c>bifrost.db.execute</c>.</summary>
    public const string ExecuteActivityName = "bifrost.db.execute";

    internal static readonly ActivitySource Activities = new(InstrumentName, InstrumentationVersion);
    internal static readonly Meter Meter = new(InstrumentName, InstrumentationVersion);
    internal static readonly Counter<long> Rows = Meter.CreateCounter<long>("bifrost.db.rows", "rows", "Rows written or read by a batch metadata statement.");
    internal static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("bifrost.db.duration", "s", "Elapsed time of a batch metadata statement.");

    private static readonly DbScope EmptyScope = new(null, string.Empty, string.Empty, string.Empty);

    /// <summary>Starts one statement scope. Returns a shared empty scope when nothing is listening.</summary>
    public static DbScope Start(string schema, string table, string operation)
    {
        if (!Activities.HasListeners())
        {
            return EmptyScope;
        }

        var activity = Activities.StartActivity(ExecuteActivityName, ActivityKind.Client);
        if (activity is not null)
        {
            activity.SetTag("bifrost.schema", schema);
            activity.SetTag("bifrost.table", table);
            activity.SetTag("bifrost.operation", operation);
        }

        return new DbScope(activity, schema, table, operation);
    }

    private static KeyValuePair<string, object?> Tag(string key, string? value) => new(key, value);

    /// <summary>One statement scope: times the call, then records rows and duration on completion.</summary>
    public sealed class DbScope
    {
        private readonly Activity? _activity;
        private readonly long _start;
        private readonly string _schema;
        private readonly string _table;
        private readonly string _operation;
        private readonly bool _active;

        internal DbScope(Activity? activity, string schema, string table, string operation)
        {
            _activity = activity;
            _start = Stopwatch.GetTimestamp();
            _schema = schema;
            _table = table;
            _operation = operation;
            _active = activity is not null;
        }

        /// <summary>Stops timing, records duration and rows, and closes the activity.</summary>
        public void Complete(long rows)
        {
            if (!_active)
            {
                return;
            }

            var seconds = (Stopwatch.GetTimestamp() - _start) / (double)Stopwatch.Frequency;
            Duration.Record(
                seconds,
                Tag("bifrost.schema", _schema),
                Tag("bifrost.table", _table),
                Tag("bifrost.operation", _operation));
            if (rows > 0)
            {
                Rows.Add(
                    rows,
                    Tag("bifrost.schema", _schema),
                    Tag("bifrost.table", _table),
                    Tag("bifrost.operation", _operation));
            }

            _activity!.SetTag("bifrost.rows", rows);
            _activity.Dispose();
        }
    }
}