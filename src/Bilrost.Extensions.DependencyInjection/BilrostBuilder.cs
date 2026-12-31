using Bifrost.Data;
using Bifrost.Engine;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Bifrost.Extensions.DependencyInjection;

/// <summary>
/// Fluent entry point for Bifrost registration, used through
/// <c>host.Services.AddBifrost(x => x.UsePostgres(...).AddJobWorker&lt;ImportJob&gt;(...))</c> style
/// calls. Providers plug in through <see cref="IBifrostRelationalRegistrar"/> so this assembly
/// never references a database module, and telemetry through <see cref="IBifrostTelemetryConfigurer"/>
/// so it never references the telemetry module.
/// </summary>
public sealed class BifrostBuilder
{
    private readonly BatchOptions _options = new();
    private bool _relational;
    private bool _schemaOnStartup;
    private bool _coreRegistered;

    public BifrostBuilder(IServiceCollection services, IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        Services = services;
        Configuration = configuration;
        Services.AddSingleton(_options);
    }

    /// <summary>The service collection being configured.</summary>
    public IServiceCollection Services { get; }

    /// <summary>Optional configuration, used to read connection strings by name.</summary>
    public IConfiguration? Configuration { get; }

    /// <summary>Bifrost options shared by all registrations (chunk size, context limit, schema).</summary>
    public BatchOptions Options => _options;

    /// <summary>Uses the in-memory job repository (no database, no schema).</summary>
    public BifrostBuilder UseInMemory()
    {
        Services.AddSingleton<InMemoryJobRepository>();
        Services.AddSingleton<IJobRepository>(sp => sp.GetRequiredService<InMemoryJobRepository>());
        Services.AddSingleton<IJobExplorer>(sp => sp.GetRequiredService<InMemoryJobRepository>());
        return this;
    }

    /// <summary>Registers a relational provider: connection factory, dialect, serializer, repository, explorer.</summary>
    public BifrostBuilder UseRelational(IBifrostRelationalRegistrar registrar, string connectionString, string schemaName = "bifrost")
    {
        ArgumentNullException.ThrowIfNull(registrar);
        ArgumentException.ThrowIfNullOrEmpty(connectionString);
        ArgumentException.ThrowIfNullOrEmpty(schemaName);
        registrar.Register(Services, connectionString, schemaName);
        _relational = true;
        return this;
    }

    /// <summary>Generic form of <see cref="UseRelational"/>, AOT friendly: <c>x.UseRegistrar&lt;PostgresRelationalRegistrar&gt;(cs)</c>.</summary>
    public BifrostBuilder UseRegistrar<TRegistrar>(string connectionString, string schemaName = "bifrost")
        where TRegistrar : IBifrostRelationalRegistrar, new()
        => UseRelational(new TRegistrar(), connectionString, schemaName);

    /// <summary>Default chunk size for steps built from the builder defaults.</summary>
    public BifrostBuilder UseChunkSize(int chunkSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(chunkSize);
        _options.DefaultChunkSize = chunkSize;
        return this;
    }

    /// <summary>Replaces the execution context serializer (default: source-generated JSON).</summary>
    public BifrostBuilder UseSerializer(IExecutionContextSerializer serializer)
    {
        ArgumentNullException.ThrowIfNull(serializer);
        Services.AddSingleton(serializer);
        return this;
    }

    /// <summary>Creates the batch schema at startup for a relational provider (idempotent DDL).</summary>
    public BifrostBuilder EnsureSchemaOnStartup(bool enabled = true)
    {
        _schemaOnStartup = enabled;
        return this;
    }

    /// <summary>Registers a job so it is reachable by name through <see cref="IJobOperator"/>.</summary>
    public BifrostBuilder AddJob<TJob>()
        where TJob : class, IJob
    {
        Services.AddSingleton<TJob>();
        Services.AddSingleton<IJob>(sp => sp.GetRequiredService<TJob>());
        return this;
    }

    /// <summary>Registers a job and a hosted service that launches it. When <c>runOnStartup</c> is
    /// false, the job is only registered and must be started through <see cref="IJobOperator"/>.</summary>
    public BifrostBuilder AddJobWorker<TJob>(string? parameters = null, bool runOnStartup = true)
        where TJob : class, IJob
    {
        AddJob<TJob>();
        Services.AddHostedService<BifrostJobWorker<TJob>>(
            sp => new BifrostJobWorker<TJob>(
                sp.GetRequiredService<IJobLauncher>(), sp.GetRequiredService<TJob>(), parameters, runOnStartup));
        return this;
    }

    /// <summary>Activates telemetry through the hook registered by the Bifrost.Telemetry module
    /// (via <c>AddBifrostTelemetry</c>). Throws when the module is not registered.</summary>
    public BifrostBuilder AddTelemetry()
    {
        IBifrostTelemetryConfigurer? configurer = null;
        for (int i = 0; i < Services.Count; i++)
        {
            if (Services[i].ServiceType == typeof(IBifrostTelemetryConfigurer)
                && Services[i].ImplementationInstance is IBifrostTelemetryConfigurer instance)
            {
                configurer = instance;
                break;
            }
        }

        if (configurer is null)
        {
            throw new InvalidOperationException(
                "AddTelemetry() needs the Bifrost.Telemetry module: call AddBifrostTelemetry() on the same " +
                "IServiceCollection before AddBifrost(...), or pass a configurer instance to AddTelemetry(configurer).");
        }

        configurer.Configure(Services);
        return this;
    }

    /// <summary>Activates telemetry with an explicit configurer instance.</summary>
    public BifrostBuilder AddTelemetry(IBifrostTelemetryConfigurer configurer)
    {
        ArgumentNullException.ThrowIfNull(configurer);
        configurer.Configure(Services);
        return this;
    }

    /// <summary>Adds a health check that probes the job store through <see cref="IJobExplorer"/>.</summary>
    public BifrostBuilder AddHealthCheck()
    {
        Services.AddHealthChecks().AddCheck<BifrostHealthCheck>("bifrost");
        return this;
    }

    /// <summary>Finishes registration: launcher, operator, registry, and optional schema initialization.
    /// Public so test harnesses and advanced hosts can register jobs on an already-configured
    /// <see cref="IServiceCollection"/> without re-running the whole builder pipeline.</summary>
    public void Finish()
    {
        if (!_coreRegistered)
        {
            Services.AddSingleton<BifrostJobRegistry>();
            Services.AddSingleton<IJobRegistry>(sp => sp.GetRequiredService<BifrostJobRegistry>());
            Services.AddSingleton<IJobLauncher>(sp => new DefaultJobLauncher(sp.GetRequiredService<IJobRepository>()));
            Services.AddSingleton<IJobOperator>(sp => new DefaultJobOperator(
                sp.GetRequiredService<IJobRegistry>(),
                sp.GetRequiredService<IJobLauncher>(),
                sp.GetRequiredService<IJobExplorer>()));
            _coreRegistered = true;
        }

        if (_relational && _schemaOnStartup)
        {
            int firstHostedService = 0;
            while (firstHostedService < Services.Count &&
                   Services[firstHostedService].ServiceType != typeof(IHostedService))
            {
                firstHostedService++;
            }

            Services.Insert(
                firstHostedService,
                ServiceDescriptor.Singleton<IHostedService, BifrostSchemaInitializationService>());
        }
    }
}