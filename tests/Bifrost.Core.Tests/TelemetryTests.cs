using System.Diagnostics;
using System.Diagnostics.Metrics;

using Bifrost.Testing;

namespace Bifrost.Core.Tests;

/// <summary>
/// First-order telemetry assertions: the engine must emit the job / step / chunk activities
/// on the "Bifrost" source and the item counters on the "Bifrost" meter.
/// The listener must stay rooted in a local variable, and the engine ends its activities
/// through Activity.Stop, so capture happens on ActivityStopped. The listeners are global
/// process state, so these tests run outside of parallel execution.
/// </summary>
[NotInParallel]
public class TelemetryTests
{
    [Test]
    public async Task Job_Emits_JobStepAndChunkActivities()
    {
        var activities = new List<string>();
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Bifrost",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => activities.Add(activity.OperationName),
        };
        ActivitySource.AddActivityListener(listener);

        await using var harness = BatchHarness.InMemory().RegisterJob<CountJob>();
        await harness.RunAsync<CountJob>();

        await Assert.That(activities).Contains("bifrost.job");
        await Assert.That(activities).Contains("bifrost.step");
        await Assert.That(activities).Contains("bifrost.chunk");
        listener.Dispose();
    }

    [Test]
    public async Task Job_Emits_ItemCounters()
    {
        var measurements = new Dictionary<string, long>();
        var meterListener = new MeterListener();
        meterListener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == "Bifrost")
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        meterListener.SetMeasurementEventCallback<long>((instrument, value, tags, state) =>
            measurements[instrument.Name] = measurements.GetValueOrDefault(instrument.Name) + value);
        meterListener.Start();

        await using var harness = BatchHarness.InMemory().RegisterJob<CountJob>();
        await harness.RunAsync<CountJob>();

        await Assert.That(measurements.GetValueOrDefault("bifrost.items.read")).IsEqualTo(6);
        await Assert.That(measurements.GetValueOrDefault("bifrost.items.written")).IsEqualTo(5);
        await Assert.That(measurements.GetValueOrDefault("bifrost.items.filtered")).IsEqualTo(1);
        await Assert.That(measurements.GetValueOrDefault("bifrost.chunks.committed")).IsEqualTo(2);
        meterListener.Dispose();
    }
}