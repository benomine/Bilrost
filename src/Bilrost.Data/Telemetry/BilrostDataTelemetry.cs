using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Bilrost.Data;

/// <summary>
/// Minimal, listener-aware observability for the data layer, built only on the base class library:
/// an <see cref="ActivitySource"/> named <c>Bilrost.Data</c> publishing the activity
/// <c>bilrost.db.execute</c> (tags <c>bilrost.schema</c>, <c>bilrost.table</c>,
/// <c>bilrost.operation</c>) and a <see cref="Meter"/> named <c>Bilrost.Data</c> with the
/// instruments <c>bilrost.db.rows</c> (row counter) and <c>bilrost.db.duration</c>
/// (histogram in seconds). No OpenTelemetry package is referenced here; the
/// <c>Bilrost.Telemetry</c> module attaches these to OpenTelemetry later.
/// When no activity listener is attached, <see cref="Start"/> allocates nothing.
/// </summary>
public static class BilrostDataTelemetry
{
    private const string InstrumentName = "Bilrost.Data";

    /// <summary>Version reported by the activity source and the meter.</summary>
    public const string InstrumentationVersion = "1.0.0";

    /// <summary>Name of the statement activity: <c>bilrost.db.execute</c>.</summary>
    public const string ExecuteActivityName = "bilrost.db.execute";

    internal static readonly ActivitySource Activities = new(InstrumentName, InstrumentationVersion);
    internal static readonly Meter Meter = new(InstrumentName, InstrumentationVersion);
    internal static readonly Counter<long> Rows = Meter.CreateCounter<long>("bilrost.db.rows", "rows", "Rows written or read by a batch metadata statement.");
    internal static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("bilrost.db.duration", "s", "Elapsed time of a batch metadata statement.");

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
            activity.SetTag("bilrost.schema", schema);
            activity.SetTag("bilrost.table", table);
            activity.SetTag("bilrost.operation", operation);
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
                Tag("bilrost.schema", _schema),
                Tag("bilrost.table", _table),
                Tag("bilrost.operation", _operation));
            if (rows > 0)
            {
                Rows.Add(
                    rows,
                    Tag("bilrost.schema", _schema),
                    Tag("bilrost.table", _table),
                    Tag("bilrost.operation", _operation));
            }

            _activity!.SetTag("bilrost.rows", rows);
            _activity.Dispose();
        }
    }
}