using Bifrost.Data;
using Bifrost.Data.Sqlite;
using Bifrost.Extensions.DependencyInjection;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace Bifrost.Core.Tests;

/// <summary>
/// Registration d'hôte : <c>host.AddBifrost(...)</c>, <c>services.AddBifrostJobWorker&lt;TJob&gt;()</c>,
/// les chemins fluent du <see cref="BifrostBuilder"/> (taille de chunk, sérialiseur, télémétrie,
/// schéma au démarrage), les noms du registre, le contrôle de santé, et l'analyse des
/// paramètres Spring-style du worker. Rien n'ouvre une base : le SQLite est un fichier temporaire.
/// </summary>
[NotInParallel]
public sealed class HostRegistrationTests
{
    /// <summary>Job sans dépendance pour le registre : il enregistre son paramètre de lancement.</summary>
    sealed class ProbeJob : IJob
    {
        public static JobParameters Last = JobParameters.Empty;

        public string Name => "probe-job";
        public string JobConfigurationName => "probe-job";
        public IJobParametersIncrementer? RunIncrementer => null;
        public bool Restartable => true;

        public ValueTask<JobExecution> StartAsync(JobExecution jobExecution, CancellationToken cancellationToken)
        {
            Last = jobExecution.JobParameters;
            jobExecution.Status = JobStatus.Completed;
            jobExecution.ExitStatus = ExitStatus.Completed;
            jobExecution.EndTime = DateTimeOffset.UtcNow;
            jobExecution.Active = false;
            return ValueTask.FromResult(jobExecution);
        }
    }

    /// <summary>Sérialiseur factice : sert à vérifier que <c>UseSerializer</c> enregistre bien l'instance.</summary>
    sealed class FakeSerializer : IExecutionContextSerializer
    {
        public int GetByteCount(ExecutionContext context) => 0;

        public bool TrySerialize(ExecutionContext context, Span<byte> destination, out int bytesWritten)
        {
            bytesWritten = 0;
            return false;
        }

        public int Serialize(ExecutionContext context, System.Buffers.IBufferWriter<byte> destination) => 0;

        public ExecutionContext? Deserialize(ReadOnlySpan<byte> utf8Json) => null;

        public ExecutionContext? Deserialize(string json) => null;
    }

    /// <summary>Configureur de télémétrie factice : compte les appels, sans dépendre du module Telemetry.</summary>
    sealed class RecordingConfigurer : IBifrostTelemetryConfigurer
    {
        public int Calls;

        public void Configure(IServiceCollection services) => Calls++;
    }

    /// <summary>Explorateur cassé : le contrôle de santé doit rendre l'application non saine.</summary>
    sealed class BrokenExplorer : IJobExplorer
    {
        public JobExecution? GetJobExecution(long id) => null;
        public JobInstance? GetJobInstance(string jobName, JobParameters jobParameters) => null;
        public IReadOnlyList<JobInstance> GetJobInstances(string jobName, int offset, int limit) => [];
        public IReadOnlyList<JobExecution> GetJobExecutionsForJob(JobInstance instance) => [];
        public IReadOnlyList<StepExecution> GetStepExecutions(long jobExecutionId) => [];
        public int GetJobInstanceCount(string jobName) => 0;
        public IReadOnlyList<StepExecution> GetLastStepExecutions() => throw new InvalidOperationException("store down");
    }

    static ServiceProvider Build(Action<BifrostBuilder> configure)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddBifrost(configure);
        return services.BuildServiceProvider();
    }

    static void ExpectThrow<TException>(Action action)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        Assert.Fail($"Expected {typeof(TException).Name}.");
    }

    [Test]
    public async Task Host_Builder_Registers_The_Operations_Services()
    {
        var host = new HostApplicationBuilder();
        BifrostBuilder builder = host.AddBifrost(x => x.UseInMemory().AddJob<CountJob>());

        using ServiceProvider provider = host.Services.BuildServiceProvider();
        await Assert.That(provider.GetRequiredService<IJobOperator>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IJobLauncher>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IJobExplorer>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<BifrostJobRegistry>().Get("count-job")).IsNotNull();
        await Assert.That(builder.Options).IsNotNull();
        await Assert.That(builder.Options.DefaultChunkSize).IsEqualTo(100);
    }

    [Test]
    public async Task Host_Builder_Guards_Its_Arguments()
    {
        var host = new HostApplicationBuilder();

        ExpectThrow<ArgumentNullException>(() => BifrostHostExtensions.AddBifrost(null!, x => x.UseInMemory()));
        ExpectThrow<ArgumentNullException>(() => host.AddBifrost(null!));
        ExpectThrow<ArgumentNullException>(() => new BifrostBuilder(null!));

        ExpectThrow<ArgumentOutOfRangeException>(() => new BifrostBuilder(new ServiceCollection()).UseChunkSize(0));
        ExpectThrow<ArgumentOutOfRangeException>(() => new BifrostBuilder(new ServiceCollection()).UseChunkSize(-1));
        ExpectThrow<ArgumentNullException>(() => new BifrostBuilder(new ServiceCollection()).UseSerializer(null!));
        ExpectThrow<ArgumentNullException>(() => new BifrostJobRegistry(null!));
        ExpectThrow<ArgumentNullException>(() => new BifrostHealthCheck(null!));
    }

    [Test]
    public async Task Job_Worker_Launches_Its_Job_At_Startup()
    {
        CountJob.Written.Clear();
        var services = new ServiceCollection();
        services.AddBifrost(x => x.UseInMemory());
        services.AddBifrostJobWorker<CountJob>("run.id=1");

        ExpectThrow<ArgumentNullException>(
            () => BifrostHostExtensions.AddBifrostJobWorker<CountJob>(null!));

        using ServiceProvider provider = services.BuildServiceProvider();
        List<BifrostJobWorker<CountJob>> workers =
            [.. provider.GetRequiredService<IEnumerable<IHostedService>>().OfType<BifrostJobWorker<CountJob>>()];

        await Assert.That(workers.Count).IsEqualTo(1);
        await workers[0].StartAsync(CancellationToken.None);
        await Assert.That(CountJob.Written.Count).IsEqualTo(5);
        await workers[0].StopAsync(CancellationToken.None);
    }

    [Test]
    public async Task Worker_Parses_The_Spring_Parameter_String()
    {
        CountJob.Written.Clear();
        using ServiceProvider provider = Build(x => x
            .UseInMemory()
            .AddJobWorker<CountJob>("run.id=7;file=orders.csv ratio=1.5 bad =x", runOnStartup: true));

        foreach (IHostedService hosted in provider.GetRequiredService<IEnumerable<IHostedService>>())
        {
            await hosted.StartAsync(CancellationToken.None);
        }

        JobParameters parsed = provider.GetRequiredService<IJobExplorer>().GetLastStepExecutions().First().JobParameters;
        await Assert.That(parsed.Count).IsEqualTo(3);
        await Assert.That(parsed.GetAsLong("run.id")).IsEqualTo(7L);
        await Assert.That(parsed.GetAsString("file")).IsEqualTo("orders.csv");
        await Assert.That(parsed.GetAsDouble("ratio")).IsEqualTo(1.5d);

        // Sans chaîne de paramètres, le worker lance le job avec des paramètres vides.
        ProbeJob.Last = new JobParametersBuilder().AddString("left", "over").ToJobParameters();
        using ServiceProvider bare = Build(x => x.UseInMemory().AddJobWorker<ProbeJob>(null, runOnStartup: true));
        foreach (IHostedService hosted in bare.GetRequiredService<IEnumerable<IHostedService>>())
        {
            await hosted.StartAsync(CancellationToken.None);
        }

        await Assert.That(ProbeJob.Last.IsEmpty).IsTrue();
    }

    [Test]
    public async Task Worker_Without_Startup_Launch_Only_Stops_Cleanly()
    {
        CountJob.Written.Clear();
        using ServiceProvider provider = Build(x => x.UseInMemory().AddJob<CountJob>());

        var launcher = provider.GetRequiredService<IJobLauncher>();
        var job = provider.GetRequiredService<CountJob>();

        ExpectThrow<ArgumentNullException>(() => new BifrostJobWorker<CountJob>(null!, job, null, true));
        ExpectThrow<ArgumentNullException>(() => new BifrostJobWorker<CountJob>(launcher, null!, null, true));

        var worker = new BifrostJobWorker<CountJob>(launcher, job, "run.id=3", runOnStartup: false);
        await worker.StartAsync(CancellationToken.None);
        await Assert.That(CountJob.Written.IsEmpty).IsTrue();
        await worker.StopAsync(CancellationToken.None);

        // Le job reste atteignable par l'opérateur, comme avec AddJob.
        long id = await provider.GetRequiredService<IJobOperator>().StartAsync("count-job", null, CancellationToken.None);
        await Assert.That(id).IsGreaterThan(0L);
        await Assert.That(CountJob.Written.Count).IsEqualTo(5);
    }

    [Test]
    public async Task Registry_Lists_Every_Registered_Job_Name()
    {
        using ServiceProvider provider = Build(x => x.UseInMemory().AddJob<CountJob>().AddJob<ProbeJob>());

        var registry = provider.GetRequiredService<BifrostJobRegistry>();
        await Assert.That(registry.Names.Count).IsEqualTo(2);
        await Assert.That(registry.Names).Contains("count-job");
        await Assert.That(registry.Names).Contains("probe-job");
        await Assert.That(registry.Get("missing")).IsNull();
    }

    [Test]
    public async Task Builder_Chunk_Size_And_Serializer_Round_Trip()
    {
        var services = new ServiceCollection();
        var serializer = new FakeSerializer();
        services.AddBifrost(x => x
            .UseInMemory()
            .UseChunkSize(250)
            .UseSerializer(serializer));

        using ServiceProvider provider = services.BuildServiceProvider();
        await Assert.That(provider.GetRequiredService<BatchOptions>().DefaultChunkSize).IsEqualTo(250);
        await Assert.That(provider.GetRequiredService<IExecutionContextSerializer>()).IsEqualTo(serializer);
    }

    [Test]
    public async Task Telemetry_Without_A_Registered_Configurer_Fails()
    {
        ExpectThrow<InvalidOperationException>(() => new BifrostBuilder(new ServiceCollection()).AddTelemetry());
        ExpectThrow<ArgumentNullException>(() => new BifrostBuilder(new ServiceCollection()).AddTelemetry(null!));

        // Le module est présent : la boucle de scan trouve l'instance enregistrée.
        var found = new RecordingConfigurer();
        var withModule = new ServiceCollection();
        withModule.AddSingleton<IBifrostTelemetryConfigurer>(found);
        new BifrostBuilder(withModule).AddTelemetry();
        await Assert.That(found.Calls).IsEqualTo(1);
    }

    [Test]
    public async Task Telemetry_Uses_The_Registered_Or_Explicit_Configurer()
    {
        var registered = new RecordingConfigurer();
        var services = new ServiceCollection();
        services.AddSingleton<IBifrostTelemetryConfigurer>(registered);
        services.AddBifrost(x => x.UseInMemory().AddTelemetry());
        await Assert.That(registered.Calls).IsEqualTo(1);

        var explicitConfigurer = new RecordingConfigurer();
        var other = new ServiceCollection();
        other.AddBifrost(x => x.UseInMemory().AddTelemetry(explicitConfigurer));
        await Assert.That(explicitConfigurer.Calls).IsEqualTo(1);

        using ServiceProvider provider = other.BuildServiceProvider();
        await Assert.That(provider.GetRequiredService<IJobOperator>()).IsNotNull();
    }

    [Test]
    public async Task Health_Check_Is_Healthy_On_Memory_And_Unhealthy_On_A_Dead_Store()
    {
        using ServiceProvider provider = Build(x => x.UseInMemory().AddHealthCheck());
        HealthReport report = await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync(CancellationToken.None);
        await Assert.That(report.Entries["bifrost"].Status).IsEqualTo(HealthStatus.Healthy);

        var context = new HealthCheckContext();
        HealthCheckResult healthy = await new BifrostHealthCheck(provider.GetRequiredService<IJobExplorer>())
            .CheckHealthAsync(context, CancellationToken.None);
        await Assert.That(healthy.Description).Contains("reachable");

        HealthCheckResult unhealthy = await new BifrostHealthCheck(new BrokenExplorer())
            .CheckHealthAsync(context, CancellationToken.None);
        await Assert.That(unhealthy.Status).IsEqualTo(HealthStatus.Unhealthy);
        await Assert.That(unhealthy.Exception!.Message).IsEqualTo("store down");
    }

    [Test]
    public async Task Schema_Initialization_Service_Initializes_And_Stops()
    {
        string database = Path.Combine(Path.GetTempPath(), $"bifrost-host-{Guid.NewGuid():N}.db");
        try
        {
            using ServiceProvider provider = Build(x => x
                .UseSqlite($"Data Source={database}")
                .EnsureSchemaOnStartup()
                .AddJob<CountJob>());

            List<BifrostSchemaInitializationService> services =
                [.. provider.GetRequiredService<IEnumerable<IHostedService>>().OfType<BifrostSchemaInitializationService>()];

            await Assert.That(services.Count).IsEqualTo(1);
            await services[0].StartAsync(CancellationToken.None);
            await services[0].StopAsync(CancellationToken.None);

            // Le schéma est prêt : le lancement relationnel persiste l'exécution.
            long id = await provider.GetRequiredService<IJobOperator>().StartAsync("count-job", null, CancellationToken.None);
            await Assert.That(id).IsGreaterThan(0L);
            await Assert.That(provider.GetRequiredService<IJobExplorer>().GetJobExecution(id)!.Status).IsEqualTo(JobStatus.Completed);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(database);
        }
    }
}