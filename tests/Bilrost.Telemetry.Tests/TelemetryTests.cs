using System.Diagnostics;
using System.Diagnostics.Metrics;

using Bilrost.Extensions.DependencyInjection;
using Bilrost.Telemetry;
using Bilrost.Testing;
using Bilrost.Tests.Shared;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Bilrost.Telemetry.Tests;

/// <summary>
/// First-order telemetry assertions: the engine must emit the job / step / chunk activities
/// on the "Bilrost" source and the item counters on the "Bilrost" meter.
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
            ShouldListenTo = source => source.Name == "Bilrost",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => activities.Add(activity.OperationName),
        };
        ActivitySource.AddActivityListener(listener);

        await using var harness = BatchHarness.InMemory().RegisterJob<CountJob>();
        await harness.RunAsync<CountJob>();

        await Assert.That(activities).Contains("bilrost.job");
        await Assert.That(activities).Contains("bilrost.step");
        await Assert.That(activities).Contains("bilrost.chunk");
        listener.Dispose();
    }

    [Test]
    public async Task Job_Emits_ItemCounters()
    {
        var measurements = new Dictionary<string, long>();
        var meterListener = new MeterListener();
        meterListener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == "Bilrost")
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        meterListener.SetMeasurementEventCallback<long>((instrument, value, tags, state) =>
            measurements[instrument.Name] = measurements.GetValueOrDefault(instrument.Name) + value);
        meterListener.Start();

        await using var harness = BatchHarness.InMemory().RegisterJob<CountJob>();
        await harness.RunAsync<CountJob>();

        await Assert.That(measurements.GetValueOrDefault("bilrost.items.read")).IsEqualTo(6);
        await Assert.That(measurements.GetValueOrDefault("bilrost.items.written")).IsEqualTo(5);
        await Assert.That(measurements.GetValueOrDefault("bilrost.items.filtered")).IsEqualTo(1);
        await Assert.That(measurements.GetValueOrDefault("bilrost.chunks.committed")).IsEqualTo(2);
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
            ShouldListenTo = source => source.Name == "Bilrost",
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
            if (instrument.Meter.Name == "Bilrost")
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

        var jobActivity = activities.Single(activity => activity.Name == "bilrost.job");
        Dictionary<string, object?> jobTags = jobActivity.Tags;
        await Assert.That(jobActivity.Version).IsEqualTo("1.0.0");
        await Assert.That(jobTags["bilrost.job.name"]).IsEqualTo("telemetry-metadata");
        await Assert.That(jobTags["bilrost.job.execution_id"] is long).IsTrue();
        await Assert.That(jobTags["bilrost.job.parameters"] is string signature && !string.IsNullOrEmpty(signature)).IsTrue();

        Dictionary<string, object?> stepTags = activities.Single(activity => activity.Name == "bilrost.step").Tags;
        await Assert.That(stepTags["bilrost.step.name"]).IsEqualTo("telemetry-metadata");
        await Assert.That(stepTags["bilrost.step.execution_id"] is long).IsTrue();

        var chunks = activities.Where(activity => activity.Name == "bilrost.chunk").ToArray();
        await Assert.That(chunks.Length).IsEqualTo(3);
        await Assert.That(chunks.All(chunk =>
            chunk.Tags["bilrost.step.name"] as string == "telemetry-metadata" &&
            chunk.Tags["bilrost.chunk.size"] is int size && size == 2 &&
            chunk.Tags["bilrost.chunk.items"] is int)).IsTrue();
        await Assert.That(chunks.Select(chunk => (int)chunk.Tags["bilrost.chunk.items"]!).Order().SequenceEqual(new[] { 0, 2, 2 })).IsTrue();

        await Assert.That(instruments.Count).IsEqualTo(7);
        await Assert.That(instruments.All(instrument =>
            !string.IsNullOrEmpty(instrument.Value.Unit) &&
            !string.IsNullOrEmpty(instrument.Value.Description) &&
            instrument.Value.Version == "1.0.0")).IsTrue();
        await Assert.That(new[]
        {
            "bilrost.items.read",
            "bilrost.items.written",
            "bilrost.items.filtered",
            "bilrost.items.skipped",
            "bilrost.chunks.committed",
            "bilrost.step.duration",
            "bilrost.job.duration",
        }.All(instruments.ContainsKey)).IsTrue();

        var read = longMeasurements.Single(measurement => measurement.Instrument == "bilrost.items.read");
        var written = longMeasurements.Single(measurement => measurement.Instrument == "bilrost.items.written");
        var filtered = longMeasurements.Single(measurement => measurement.Instrument == "bilrost.items.filtered");
        await Assert.That(read.Value).IsEqualTo(4L);
        await Assert.That(written.Value).IsEqualTo(4L);
        await Assert.That(filtered.Value).IsEqualTo(0L);
        await Assert.That(read.Tags["bilrost.step.name"]).IsEqualTo("telemetry-metadata");
        await Assert.That(written.Tags["bilrost.step.name"]).IsEqualTo("telemetry-metadata");
        await Assert.That(filtered.Tags["bilrost.step.name"]).IsEqualTo("telemetry-metadata");

        var skipped = longMeasurements.Where(measurement => measurement.Instrument == "bilrost.items.skipped").ToArray();
        await Assert.That(skipped.Length).IsEqualTo(3);
        await Assert.That(skipped.All(measurement =>
            measurement.Value == 0L &&
            measurement.Tags["bilrost.skip.phase"] is string phase &&
            phase is "read" or "process" or "write")).IsTrue();

        var commits = longMeasurements.Where(measurement => measurement.Instrument == "bilrost.chunks.committed").ToArray();
        await Assert.That(commits.Length).IsEqualTo(2);
        await Assert.That(commits.All(commit =>
            commit.Value == 1L &&
            commit.Tags["bilrost.chunk.items"] is int itemCount && itemCount == 2)).IsTrue();

        var stepDuration = doubleMeasurements.Single(measurement => measurement.Instrument == "bilrost.step.duration");
        var jobDuration = doubleMeasurements.Single(measurement => measurement.Instrument == "bilrost.job.duration");
        await Assert.That(stepDuration.Value > 0d).IsTrue();
        await Assert.That(jobDuration.Value > 0d).IsTrue();
        await Assert.That(stepDuration.Tags["bilrost.step.name"]).IsEqualTo("telemetry-metadata");
        await Assert.That(stepDuration.Tags["bilrost.step.status"]).IsEqualTo(nameof(StepStatus.Completed));
        await Assert.That(jobDuration.Tags["bilrost.job.name"]).IsEqualTo("telemetry-metadata");
        await Assert.That(jobDuration.Tags["bilrost.job.status"]).IsEqualTo(nameof(JobStatus.Completed));
    }

    // ---------- BilrostTelemetryListener ----------

    [Test]
    public async Task BilrostListener_Captures_Activity_Start_And_Stop()
    {
        var started = new List<string>();
        var stopped = new List<string>();

        var config = new BilrostTelemetryConfiguration
        {
            ActivityStartCallback = activity => started.Add(activity.OperationName!),
            ActivityStopCallback = activity => stopped.Add(activity.OperationName!),
        };

        using (new BilrostTelemetryListener(Options.Create(config)))
        {
            await RunChunkedJobAsync("telemetry-activities", 4, 2);
        }

        await Assert.That(started).Contains("bilrost.job");
        await Assert.That(started).Contains("bilrost.step");
        await Assert.That(started).Contains("bilrost.chunk");
        // The engine stops every activity it starts.
        await Assert.That(started.Count).IsEqualTo(stopped.Count);
    }

    [Test]
    public async Task BilrostListener_Captures_Item_And_Chunk_Counters()
    {
        var longs = new List<(string Instrument, long Value)>();

        var config = new BilrostTelemetryConfiguration
        {
            LongMeasurementCallback = (instrument, value, tags) => longs.Add((instrument.Name, value)),
        };

        using (new BilrostTelemetryListener(Options.Create(config)))
        {
            await RunChunkedJobAsync("telemetry-counters", 4, 2);
        }

        await Assert.That(Sum(longs, "bilrost.items.read")).IsEqualTo(4);
        await Assert.That(Sum(longs, "bilrost.items.written")).IsEqualTo(4);
        await Assert.That(Sum(longs, "bilrost.chunks.committed")).IsEqualTo(2);
        await Assert.That(Sum(longs, "bilrost.items.filtered")).IsEqualTo(0);
    }

    [Test]
    public async Task BilrostListener_Captures_Duration_Histograms()
    {
        var names = new List<string>();

        var config = new BilrostTelemetryConfiguration
        {
            DoubleMeasurementCallback = (instrument, value, tags) =>
            {
                if (value >= 0d)
                {
                    names.Add(instrument.Name);
                }
            },
        };

        using (new BilrostTelemetryListener(Options.Create(config)))
        {
            await RunChunkedJobAsync("telemetry-duration", 2, 2);
        }

        await Assert.That(names).Contains("bilrost.step.duration");
        await Assert.That(names).Contains("bilrost.job.duration");
    }

    [Test]
    public async Task BilrostListener_Ignores_Meters_Outside_The_Configuration()
    {
        var names = new List<string>();

        var config = new BilrostTelemetryConfiguration
        {
            MeterNames = new[] { "Bilrost.Other" },
            LongMeasurementCallback = (instrument, value, tags) => names.Add(instrument.Name),
        };

        using (new BilrostTelemetryListener(Options.Create(config)))
        {
            await RunChunkedJobAsync("telemetry-filtered-meter", 2, 2);
        }

        await Assert.That(names.Count).IsEqualTo(0);
    }

    [Test]
    public async Task BilrostListener_Ignores_Sources_Outside_The_Configuration()
    {
        var started = new List<string>();

        var config = new BilrostTelemetryConfiguration
        {
            ActivitySourceNames = new[] { BilrostTelemetryOptions.DataActivitySourceName },
            ActivityStartCallback = activity => started.Add(activity.OperationName!),
        };

        using var listener = new BilrostTelemetryListener(Options.Create(config));
        using var probeListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Bilrost.NotListed",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
        };
        ActivitySource.AddActivityListener(probeListener);
        using var source = new ActivitySource("Bilrost.NotListed", "1.0.0");
        using Activity? activity = source.StartActivity("ignored");

        await Assert.That(started.Count).IsEqualTo(0);
        await Assert.That(activity).IsNotNull();
    }

    [Test]
    public async Task BilrostListener_Captures_The_Data_Layer_Activity()
    {
        var started = new List<string>();

        var config = new BilrostTelemetryConfiguration
        {
            ActivityStartCallback = activity => started.Add(activity.OperationName!),
        };

        using var listener = new BilrostTelemetryListener(Options.Create(config));
        using var source = new ActivitySource(BilrostTelemetryOptions.DataActivitySourceName, "1.0.0");
        using Activity? activity = source.StartActivity("bilrost.db.execute");

        await Assert.That(started.Count).IsEqualTo(1);
        await Assert.That(started[0]).IsEqualTo("bilrost.db.execute");
    }

    [Test]
    public async Task Configuration_Defaults_Target_The_Engine_And_The_Data_Layer()
    {
        var config = new BilrostTelemetryConfiguration();

        await Assert.That(config.ActivitySourceNames.Length).IsEqualTo(2);
        await Assert.That(config.ActivitySourceNames[0]).IsEqualTo(BilrostTelemetryOptions.ActivitySourceName);
        await Assert.That(config.ActivitySourceNames[1]).IsEqualTo(BilrostTelemetryOptions.DataActivitySourceName);
        await Assert.That(config.MeterNames).Contains(BilrostTelemetryOptions.MeterName);
        await Assert.That(config.ActivityStartCallback).IsNull();
        await Assert.That(config.LongMeasurementCallback).IsNull();
    }

    // ---------- Registration DI ----------

    [Test]
    public async Task AddBilrostTelemetry_Registers_Listener_Configurer_And_Options()
    {
        IServiceCollection services = new ServiceCollection();

        services.AddBilrostTelemetry(config => config.MeterNames = new[] { "Bilrost.Custom" });

        using var provider = services.BuildServiceProvider();

        await Assert.That(provider.GetRequiredService<BilrostTelemetryListener>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IBilrostTelemetryConfigurer>()).IsNotNull();
        await Assert.That(
            provider.GetRequiredService<IOptions<BilrostTelemetryConfiguration>>().Value.MeterNames[0])
            .IsEqualTo("Bilrost.Custom");
    }

    [Test]
    public async Task Configurer_Registers_The_Telemetry_Listener()
    {
        IServiceCollection services = new ServiceCollection();
        new BilrostTelemetryConfigurer().Configure(services);

        using var provider = services.BuildServiceProvider();

        await Assert.That(provider.GetRequiredService<BilrostTelemetryListener>()).IsNotNull();
    }

    // ---------- Ponts OpenTelemetry ----------

    [Test]
    public async Task AddBilrostInstrumentation_Exports_The_Bilrost_Sources()
    {
        var exported = new List<Activity>();

        using var provider = Sdk.CreateTracerProviderBuilder()!
            .AddBilrostInstrumentation()
            .AddInMemoryExporter(exported)
            .Build();

        using var source = new ActivitySource(BilrostTelemetryOptions.ActivitySourceName, "1.0.0");
        using Activity? activity = source.StartActivity("bilrost.job");
        activity?.Stop();
        provider.ForceFlush();

        await Assert.That(exported.Count).IsEqualTo(1);
        await Assert.That(exported[0].OperationName).IsEqualTo("bilrost.job");
    }

    [Test]
    public async Task AddBilrostMeters_Exports_The_Bilrost_Meter()
    {
        var exported = new List<Metric>();

        using var provider = Sdk.CreateMeterProviderBuilder()!
            .AddBilrostMeters()
            .AddInMemoryExporter(exported)
            .Build();

        using var meter = new Meter(BilrostTelemetryOptions.MeterName, "1.0.0");
        Counter<long> counter = meter.CreateCounter<long>("bilrost.items.read");
        counter.Add(3);
        provider.ForceFlush();

        await Assert.That(exported.Count).IsEqualTo(1);
        await Assert.That(exported[0].Name).IsEqualTo("bilrost.items.read");
    }

    [Test]
    public async Task Telemetry_Guards_Reject_Null_Arguments()
    {
        AssertThrows<ArgumentNullException>(() => new BilrostTelemetryListener(null!));
        AssertThrows<ArgumentNullException>(() => new BilrostTelemetryConfigurer().Configure(null!));
        AssertThrows<ArgumentNullException>(() => BilrostTelemetryExtensions.AddBilrostTelemetry(null!));
        AssertThrows<ArgumentNullException>(() => BilrostTelemetryExtensions.AddBilrostInstrumentation(null!));
        AssertThrows<ArgumentNullException>(() => BilrostTelemetryExtensions.AddBilrostMeters(null!));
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