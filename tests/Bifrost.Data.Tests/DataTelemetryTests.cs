using System.Diagnostics;
using System.Diagnostics.Metrics;

using Bifrost.Data;

namespace Bifrost.Data.Tests;

[NotInParallel]
public sealed class DataTelemetryTests
{
    [Test]
    public async Task Statement_Scopes_Record_Activities_Rows_And_Duration()
    {
        var activities = new List<(string? Schema, string? Table, string? Operation, long? Rows)>();
        var rowMeasurements = new List<(long Value, Dictionary<string, object?> Tags)>();
        var durationMeasurements = new List<(double Value, Dictionary<string, object?> Tags)>();
        var instruments = new Dictionary<string, (string? Unit, string? Description)>(StringComparer.Ordinal);

        using var activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Bifrost.Data",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => activities.Add((
                activity.GetTagItem("bifrost.schema") as string,
                activity.GetTagItem("bifrost.table") as string,
                activity.GetTagItem("bifrost.operation") as string,
                activity.GetTagItem("bifrost.rows") is long rows ? rows : null)),
        };
        ActivitySource.AddActivityListener(activityListener);

        using var meterListener = new MeterListener();
        meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == "Bifrost.Data")
            {
                instruments[instrument.Name] = (instrument.Unit, instrument.Description);
                listener.EnableMeasurementEvents(instrument);
            }
        };
        meterListener.SetMeasurementEventCallback<long>((_, value, tags, _) =>
            rowMeasurements.Add((value, tags.ToArray().ToDictionary(tag => tag.Key, tag => tag.Value, StringComparer.Ordinal))));
        meterListener.SetMeasurementEventCallback<double>((_, value, tags, _) =>
            durationMeasurements.Add((value, tags.ToArray().ToDictionary(tag => tag.Key, tag => tag.Value, StringComparer.Ordinal))));
        meterListener.Start();

        long nonzeroStart = Stopwatch.GetTimestamp();
        BifrostDataTelemetry.DbScope nonzeroScope = BifrostDataTelemetry.Start("test-schema", "BATCH_JOB_EXECUTION", "read");
        Thread.Sleep(2);
        nonzeroScope.Complete(2);
        double nonzeroElapsed = (Stopwatch.GetTimestamp() - nonzeroStart) / (double)Stopwatch.Frequency;

        long zeroStart = Stopwatch.GetTimestamp();
        BifrostDataTelemetry.DbScope zeroScope = BifrostDataTelemetry.Start("test-schema", "BATCH_STEP_EXECUTION", "read");
        Thread.Sleep(2);
        zeroScope.Complete(0);
        double zeroElapsed = (Stopwatch.GetTimestamp() - zeroStart) / (double)Stopwatch.Frequency;

        await Assert.That(activities.Count).IsEqualTo(2);
        await Assert.That(activities[0].Schema).IsEqualTo("test-schema");
        await Assert.That(activities[0].Table).IsEqualTo("BATCH_JOB_EXECUTION");
        await Assert.That(activities[0].Operation).IsEqualTo("read");
        await Assert.That(activities[0].Rows).IsEqualTo(2L);
        await Assert.That(activities[1].Rows).IsEqualTo(0L);

        await Assert.That(instruments.ContainsKey("bifrost.db.rows")).IsTrue();
        await Assert.That(instruments["bifrost.db.rows"].Unit).IsEqualTo("rows");
        await Assert.That(instruments["bifrost.db.rows"].Description).IsNotEqualTo(string.Empty);
        await Assert.That(instruments.ContainsKey("bifrost.db.duration")).IsTrue();
        await Assert.That(instruments["bifrost.db.duration"].Unit).IsEqualTo("s");
        await Assert.That(instruments["bifrost.db.duration"].Description).IsNotEqualTo(string.Empty);

        await Assert.That(rowMeasurements.Count).IsEqualTo(1);
        await Assert.That(rowMeasurements[0].Value).IsEqualTo(2L);
        await Assert.That(rowMeasurements[0].Tags["bifrost.schema"]).IsEqualTo("test-schema");
        await Assert.That(rowMeasurements[0].Tags["bifrost.table"]).IsEqualTo("BATCH_JOB_EXECUTION");
        await Assert.That(rowMeasurements[0].Tags["bifrost.operation"]).IsEqualTo("read");

        await Assert.That(durationMeasurements.Count).IsEqualTo(2);
        await Assert.That(durationMeasurements[0].Value > 0d).IsTrue();
        await Assert.That(durationMeasurements[0].Value <= nonzeroElapsed).IsTrue();
        await Assert.That(durationMeasurements[1].Value > 0d).IsTrue();
        await Assert.That(durationMeasurements[1].Value <= zeroElapsed).IsTrue();
        await Assert.That(durationMeasurements[0].Tags["bifrost.schema"]).IsEqualTo("test-schema");
        await Assert.That(durationMeasurements[0].Tags["bifrost.table"]).IsEqualTo("BATCH_JOB_EXECUTION");
        await Assert.That(durationMeasurements[0].Tags["bifrost.operation"]).IsEqualTo("read");
    }
}