using System.Diagnostics;
using System.Diagnostics.Metrics;

using Bifrost.Extensions.DependencyInjection;
using Bifrost.Telemetry;
using Bifrost.Testing;
using Bifrost.Tests.Shared;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Bifrost.Telemetry.Tests;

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

    [Test]
    public async Task Job_Emits_Instrumentation_Tags_And_Descriptions()
    {
        var activities = new List<(string Name, string? Version, Dictionary<string, object?> Tags)>();
        var longMeasurements = new List<(string Instrument, long Value, Dictionary<string, object?> Tags)>();
        var doubleMeasurements = new List<(string Instrument, double Value, Dictionary<string, object?> Tags)>();
        var instruments = new Dictionary<string, (string? Unit, string? Description, string? Version)>(StringComparer.Ordinal);

        using var activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Bifrost",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => activities.Add((
                activity.OperationName,
                activity.Source.Version,
                activity.TagObjects.ToDictionary(tag => tag.Key, tag => tag.Value, StringComparer.Ordinal))),
        };
        ActivitySource.AddActivityListener(activityListener);

        using var meterListener = new MeterListener();
        meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == "Bifrost")
            {
                instruments[instrument.Name] = (instrument.Unit, instrument.Description, instrument.Meter.Version);
                listener.EnableMeasurementEvents(instrument);
            }
        };
        meterListener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            longMeasurements.Add((
                instrument.Name,
                value,
                tags.ToArray().ToDictionary(tag => tag.Key, tag => tag.Value, StringComparer.Ordinal))));
        meterListener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
            doubleMeasurements.Add((
                instrument.Name,
                value,
                tags.ToArray().ToDictionary(tag => tag.Key, tag => tag.Value, StringComparer.Ordinal))));
        meterListener.Start();

        await RunChunkedJobAsync("telemetry-metadata", 4, 2);

        var jobActivity = activities.Single(activity => activity.Name == "bifrost.job");
        Dictionary<string, object?> jobTags = jobActivity.Tags;
        await Assert.That(jobActivity.Version).IsEqualTo("1.0.0");
        await Assert.That(jobTags["bifrost.job.name"]).IsEqualTo("telemetry-metadata");
        await Assert.That(jobTags["bifrost.job.execution_id"] is long).IsTrue();
        await Assert.That(jobTags["bifrost.job.parameters"] is string signature && !string.IsNullOrEmpty(signature)).IsTrue();

        Dictionary<string, object?> stepTags = activities.Single(activity => activity.Name == "bifrost.step").Tags;
        await Assert.That(stepTags["bifrost.step.name"]).IsEqualTo("telemetry-metadata");
        await Assert.That(stepTags["bifrost.step.execution_id"] is long).IsTrue();

        var chunks = activities.Where(activity => activity.Name == "bifrost.chunk").ToArray();
        await Assert.That(chunks.Length).IsEqualTo(3);
        await Assert.That(chunks.All(chunk =>
            chunk.Tags["bifrost.step.name"] as string == "telemetry-metadata" &&
            chunk.Tags["bifrost.chunk.size"] is int size && size == 2 &&
            chunk.Tags["bifrost.chunk.items"] is int)).IsTrue();
        await Assert.That(chunks.Select(chunk => (int)chunk.Tags["bifrost.chunk.items"]!).Order().SequenceEqual(new[] { 0, 2, 2 })).IsTrue();

        await Assert.That(instruments.Count).IsEqualTo(7);
        await Assert.That(instruments.All(instrument =>
            !string.IsNullOrEmpty(instrument.Value.Unit) &&
            !string.IsNullOrEmpty(instrument.Value.Description) &&
            instrument.Value.Version == "1.0.0")).IsTrue();
        await Assert.That(new[]
        {
            "bifrost.items.read",
            "bifrost.items.written",
            "bifrost.items.filtered",
            "bifrost.items.skipped",
            "bifrost.chunks.committed",
            "bifrost.step.duration",
            "bifrost.job.duration",
        }.All(instruments.ContainsKey)).IsTrue();

        var read = longMeasurements.Single(measurement => measurement.Instrument == "bifrost.items.read");
        var written = longMeasurements.Single(measurement => measurement.Instrument == "bifrost.items.written");
        var filtered = longMeasurements.Single(measurement => measurement.Instrument == "bifrost.items.filtered");
        await Assert.That(read.Value).IsEqualTo(4L);
        await Assert.That(written.Value).IsEqualTo(4L);
        await Assert.That(filtered.Value).IsEqualTo(0L);
        await Assert.That(read.Tags["bifrost.step.name"]).IsEqualTo("telemetry-metadata");
        await Assert.That(written.Tags["bifrost.step.name"]).IsEqualTo("telemetry-metadata");
        await Assert.That(filtered.Tags["bifrost.step.name"]).IsEqualTo("telemetry-metadata");

        var skipped = longMeasurements.Where(measurement => measurement.Instrument == "bifrost.items.skipped").ToArray();
        await Assert.That(skipped.Length).IsEqualTo(3);
        await Assert.That(skipped.All(measurement =>
            measurement.Value == 0L &&
            measurement.Tags["bifrost.skip.phase"] is string phase &&
            phase is "read" or "process" or "write")).IsTrue();

        var commits = longMeasurements.Where(measurement => measurement.Instrument == "bifrost.chunks.committed").ToArray();
        await Assert.That(commits.Length).IsEqualTo(2);
        await Assert.That(commits.All(commit =>
            commit.Value == 1L &&
            commit.Tags["bifrost.chunk.items"] is int itemCount && itemCount == 2)).IsTrue();

        var stepDuration = doubleMeasurements.Single(measurement => measurement.Instrument == "bifrost.step.duration");
        var jobDuration = doubleMeasurements.Single(measurement => measurement.Instrument == "bifrost.job.duration");
        await Assert.That(stepDuration.Value > 0d).IsTrue();
        await Assert.That(jobDuration.Value > 0d).IsTrue();
        await Assert.That(stepDuration.Tags["bifrost.step.name"]).IsEqualTo("telemetry-metadata");
        await Assert.That(stepDuration.Tags["bifrost.step.status"]).IsEqualTo(nameof(StepStatus.Completed));
        await Assert.That(jobDuration.Tags["bifrost.job.name"]).IsEqualTo("telemetry-metadata");
        await Assert.That(jobDuration.Tags["bifrost.job.status"]).IsEqualTo(nameof(JobStatus.Completed));
    }

    // ---------- BifrostTelemetryListener ----------

    [Test]
    public async Task BifrostListener_Captures_Activity_Start_And_Stop()
    {
        var started = new List<string>();
        var stopped = new List<string>();

        var config = new BifrostTelemetryConfiguration
        {
            ActivityStartCallback = activity => started.Add(activity.OperationName!),
            ActivityStopCallback = activity => stopped.Add(activity.OperationName!),
        };

        using (new BifrostTelemetryListener(Options.Create(config)))
        {
            await RunChunkedJobAsync("telemetry-activities", 4, 2);
        }

        await Assert.That(started).Contains("bifrost.job");
        await Assert.That(started).Contains("bifrost.step");
        await Assert.That(started).Contains("bifrost.chunk");
        // The engine stops every activity it starts.
        await Assert.That(started.Count).IsEqualTo(stopped.Count);
    }

    [Test]
    public async Task BifrostListener_Captures_Item_And_Chunk_Counters()
    {
        var longs = new List<(string Instrument, long Value)>();

        var config = new BifrostTelemetryConfiguration
        {
            LongMeasurementCallback = (instrument, value, tags) => longs.Add((instrument.Name, value)),
        };

        using (new BifrostTelemetryListener(Options.Create(config)))
        {
            await RunChunkedJobAsync("telemetry-counters", 4, 2);
        }

        await Assert.That(Sum(longs, "bifrost.items.read")).IsEqualTo(4);
        await Assert.That(Sum(longs, "bifrost.items.written")).IsEqualTo(4);
        await Assert.That(Sum(longs, "bifrost.chunks.committed")).IsEqualTo(2);
        await Assert.That(Sum(longs, "bifrost.items.filtered")).IsEqualTo(0);
    }

    [Test]
    public async Task BifrostListener_Captures_Duration_Histograms()
    {
        var names = new List<string>();

        var config = new BifrostTelemetryConfiguration
        {
            DoubleMeasurementCallback = (instrument, value, tags) =>
            {
                if (value >= 0d)
                {
                    names.Add(instrument.Name);
                }
            },
        };

        using (new BifrostTelemetryListener(Options.Create(config)))
        {
            await RunChunkedJobAsync("telemetry-duration", 2, 2);
        }

        await Assert.That(names).Contains("bifrost.step.duration");
        await Assert.That(names).Contains("bifrost.job.duration");
    }

    [Test]
    public async Task BifrostListener_Ignores_Meters_Outside_The_Configuration()
    {
        var names = new List<string>();

        var config = new BifrostTelemetryConfiguration
        {
            MeterNames = new[] { "Bifrost.Other" },
            LongMeasurementCallback = (instrument, value, tags) => names.Add(instrument.Name),
        };

        using (new BifrostTelemetryListener(Options.Create(config)))
        {
            await RunChunkedJobAsync("telemetry-filtered-meter", 2, 2);
        }

        await Assert.That(names.Count).IsEqualTo(0);
    }

    [Test]
    public async Task BifrostListener_Ignores_Sources_Outside_The_Configuration()
    {
        var started = new List<string>();

        var config = new BifrostTelemetryConfiguration
        {
            ActivitySourceNames = new[] { BifrostTelemetryOptions.DataActivitySourceName },
            ActivityStartCallback = activity => started.Add(activity.OperationName!),
        };

        using var listener = new BifrostTelemetryListener(Options.Create(config));
        using var probeListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Bifrost.NotListed",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
        };
        ActivitySource.AddActivityListener(probeListener);
        using var source = new ActivitySource("Bifrost.NotListed", "1.0.0");
        using Activity? activity = source.StartActivity("ignored");

        await Assert.That(started.Count).IsEqualTo(0);
        await Assert.That(activity).IsNotNull();
    }

    [Test]
    public async Task BifrostListener_Captures_The_Data_Layer_Activity()
    {
        var started = new List<string>();

        var config = new BifrostTelemetryConfiguration
        {
            ActivityStartCallback = activity => started.Add(activity.OperationName!),
        };

        using var listener = new BifrostTelemetryListener(Options.Create(config));
        using var source = new ActivitySource(BifrostTelemetryOptions.DataActivitySourceName, "1.0.0");
        using Activity? activity = source.StartActivity("bifrost.db.execute");

        await Assert.That(started.Count).IsEqualTo(1);
        await Assert.That(started[0]).IsEqualTo("bifrost.db.execute");
    }

    [Test]
    public async Task Configuration_Defaults_Target_The_Engine_And_The_Data_Layer()
    {
        var config = new BifrostTelemetryConfiguration();

        await Assert.That(config.ActivitySourceNames.Length).IsEqualTo(2);
        await Assert.That(config.ActivitySourceNames[0]).IsEqualTo(BifrostTelemetryOptions.ActivitySourceName);
        await Assert.That(config.ActivitySourceNames[1]).IsEqualTo(BifrostTelemetryOptions.DataActivitySourceName);
        await Assert.That(config.MeterNames).Contains(BifrostTelemetryOptions.MeterName);
        await Assert.That(config.ActivityStartCallback).IsNull();
        await Assert.That(config.LongMeasurementCallback).IsNull();
    }

    // ---------- Registration DI ----------

    [Test]
    public async Task AddBifrostTelemetry_Registers_Listener_Configurer_And_Options()
    {
        IServiceCollection services = new ServiceCollection();

        services.AddBifrostTelemetry(config => config.MeterNames = new[] { "Bifrost.Custom" });

        using var provider = services.BuildServiceProvider();

        await Assert.That(provider.GetRequiredService<BifrostTelemetryListener>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IBifrostTelemetryConfigurer>()).IsNotNull();
        await Assert.That(
            provider.GetRequiredService<IOptions<BifrostTelemetryConfiguration>>().Value.MeterNames[0])
            .IsEqualTo("Bifrost.Custom");
    }

    [Test]
    public async Task Configurer_Registers_The_Telemetry_Listener()
    {
        IServiceCollection services = new ServiceCollection();
        new BifrostTelemetryConfigurer().Configure(services);

        using var provider = services.BuildServiceProvider();

        await Assert.That(provider.GetRequiredService<BifrostTelemetryListener>()).IsNotNull();
    }

    // ---------- Ponts OpenTelemetry ----------

    [Test]
    public async Task AddBifrostInstrumentation_Exports_The_Bifrost_Sources()
    {
        var exported = new List<Activity>();

        using var provider = Sdk.CreateTracerProviderBuilder()!
            .AddBifrostInstrumentation()
            .AddInMemoryExporter(exported)
            .Build();

        using var source = new ActivitySource(BifrostTelemetryOptions.ActivitySourceName, "1.0.0");
        using Activity? activity = source.StartActivity("bifrost.job");
        activity?.Stop();
        provider.ForceFlush();

        await Assert.That(exported.Count).IsEqualTo(1);
        await Assert.That(exported[0].OperationName).IsEqualTo("bifrost.job");
    }

    [Test]
    public async Task AddBifrostMeters_Exports_The_Bifrost_Meter()
    {
        var exported = new List<Metric>();

        using var provider = Sdk.CreateMeterProviderBuilder()!
            .AddBifrostMeters()
            .AddInMemoryExporter(exported)
            .Build();

        using var meter = new Meter(BifrostTelemetryOptions.MeterName, "1.0.0");
        Counter<long> counter = meter.CreateCounter<long>("bifrost.items.read");
        counter.Add(3);
        provider.ForceFlush();

        await Assert.That(exported.Count).IsEqualTo(1);
        await Assert.That(exported[0].Name).IsEqualTo("bifrost.items.read");
    }

    [Test]
    public async Task Telemetry_Guards_Reject_Null_Arguments()
    {
        AssertThrows<ArgumentNullException>(() => new BifrostTelemetryListener(null!));
        AssertThrows<ArgumentNullException>(() => new BifrostTelemetryConfigurer().Configure(null!));
        AssertThrows<ArgumentNullException>(() => BifrostTelemetryExtensions.AddBifrostTelemetry(null!));
        AssertThrows<ArgumentNullException>(() => BifrostTelemetryExtensions.AddBifrostInstrumentation(null!));
        AssertThrows<ArgumentNullException>(() => BifrostTelemetryExtensions.AddBifrostMeters(null!));
    }

    /// <summary>
    /// Reads <c>items</c> items in chunks of <c>chunkSize</c>: the processor filters none
    /// and the writer accepts all, making the expected counters deterministic.
    /// </summary>
    static async Task RunChunkedJobAsync(string jobName, int items, int chunkSize)
    {
        await using var harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        var sink = new List<string>();

        IStep step = Batch.Step<string, string>(jobName)
            .Chunk(chunkSize)
            .Reader(new MemoryItemReader<string>(Enumerable.Range(1, items).Select(i => $"{jobName}-{i}").ToArray()))
            .Processor(new ItemProcessorDelegate<string, string>((item, _) => new ValueTask<string?>(item)))
            .Writer(new ItemWriterDelegate<string>((chunk, _) =>
            {
                sink.AddRange(chunk.Span);
                return ValueTask.CompletedTask;
            }))
            .Build(repository);

        IJob job = Batch.Job(jobName).Steps(step).Build(repository);
        JobParameters parameters = new JobParametersBuilder().AddLong("run.id", items).ToJobParameters();

        JobExecution execution = await harness.Launcher.StartAsync(job, parameters, CancellationToken.None);

        BatchAssertions.AssertCompleted(execution);
        await Assert.That(sink.Count).IsEqualTo(items);
    }

    static long Sum(List<(string Instrument, long Value)> measurements, string instrument)
    {
        long total = 0;
        foreach ((string name, long value) in measurements)
        {
            if (string.Equals(name, instrument, StringComparison.Ordinal))
            {
                total += value;
            }
        }

        return total;
    }

    /// <summary>Guard helper: this suite does not use TUnit's Throws API.</summary>
    static void AssertThrows<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        Assert.Fail($"Attendu {typeof(TException).Name}, aucune exception levée.");
    }
}