using System.Diagnostics;
using System.Diagnostics.Metrics;

using Bilrost.Data;

namespace Bilrost.Data.Tests;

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
            ShouldListenTo = source => source.Name == "Bilrost.Data",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => activities.Add((
                activity.GetTagItem("bilrost.schema") as string,
                activity.GetTagItem("bilrost.table") as string,
                activity.GetTagItem("bilrost.operation") as string,
                activity.GetTagItem("bilrost.rows") is long rows ? rows : null)),
        };
        ActivitySource.AddActivityListener(activityListener);

        using var meterListener = new MeterListener();
        meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == "Bilrost.Data")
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
        BilrostDataTelemetry.DbScope nonzeroScope = BilrostDataTelemetry.Start("test-schema", "BATCH_JOB_EXECUTION", "read");
        Thread.Sleep(2);
        nonzeroScope.Complete(2);
        double nonzeroElapsed = (Stopwatch.GetTimestamp() - nonzeroStart) / (double)Stopwatch.Frequency;

        long zeroStart = Stopwatch.GetTimestamp();
        BilrostDataTelemetry.DbScope zeroScope = BilrostDataTelemetry.Start("test-schema", "BATCH_STEP_EXECUTION", "read");
        Thread.Sleep(2);
        zeroScope.Complete(0);
        double zeroElapsed = (Stopwatch.GetTimestamp() - zeroStart) / (double)Stopwatch.Frequency;

        await Assert.That(activities.Count).IsEqualTo(2);
        await Assert.That(activities[0].Schema).IsEqualTo("test-schema");
        await Assert.That(activities[0].Table).IsEqualTo("BATCH_JOB_EXECUTION");
        await Assert.That(activities[0].Operation).IsEqualTo("read");
        await Assert.That(activities[0].Rows).IsEqualTo(2L);
        await Assert.That(activities[1].Rows).IsEqualTo(0L);

        await Assert.That(instruments.ContainsKey("bilrost.db.rows")).IsTrue();
        await Assert.That(instruments["bilrost.db.rows"].Unit).IsEqualTo("rows");
        await Assert.That(instruments["bilrost.db.rows"].Description).IsNotEqualTo(string.Empty);
        await Assert.That(instruments.ContainsKey("bilrost.db.duration")).IsTrue();
        await Assert.That(instruments["bilrost.db.duration"].Unit).IsEqualTo("s");
        await Assert.That(instruments["bilrost.db.duration"].Description).IsNotEqualTo(string.Empty);

        await Assert.That(rowMeasurements.Count).IsEqualTo(1);
        await Assert.That(rowMeasurements[0].Value).IsEqualTo(2L);
        await Assert.That(rowMeasurements[0].Tags["bilrost.schema"]).IsEqualTo("test-schema");
        await Assert.That(rowMeasurements[0].Tags["bilrost.table"]).IsEqualTo("BATCH_JOB_EXECUTION");
        await Assert.That(rowMeasurements[0].Tags["bilrost.operation"]).IsEqualTo("read");

        await Assert.That(durationMeasurements.Count).IsEqualTo(2);
        await Assert.That(durationMeasurements[0].Value > 0d).IsTrue();
        await Assert.That(durationMeasurements[0].Value <= nonzeroElapsed).IsTrue();
        await Assert.That(durationMeasurements[1].Value > 0d).IsTrue();
        await Assert.That(durationMeasurements[1].Value <= zeroElapsed).IsTrue();
        await Assert.That(durationMeasurements[0].Tags["bilrost.schema"]).IsEqualTo("test-schema");
        await Assert.That(durationMeasurements[0].Tags["bilrost.table"]).IsEqualTo("BATCH_JOB_EXECUTION");
        await Assert.That(durationMeasurements[0].Tags["bilrost.operation"]).IsEqualTo("read");
    }
}