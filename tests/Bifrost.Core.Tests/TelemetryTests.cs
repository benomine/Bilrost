using System.Diagnostics;
using System.Diagnostics.Metrics;

using Bifrost.Testing;

using Bifrost.Extensions.DependencyInjection;
using Bifrost.Telemetry;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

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
        // Le moteur arrête toutes les activities qu'il démarre.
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
    /// Lit <c>items</c> items par chunks de <c>chunkSize</c> : le processeur ne filtre rien
    /// et l'écrivain accepte tout, ce qui rend les compteurs attendus deterministes.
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

    /// <summary>Utilitaire de garde : la suite n'utilise pas l'API Throws de TUnit.</summary>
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
