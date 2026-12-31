using System.Data.Common;

using Bilrost.Data;
using Bilrost.Engine;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Bilrost.Extensions.DependencyInjection;

/// <summary>
/// Fluent entry point for Bilrost registration, used through
/// <c>host.Services.AddBilrost(x => x.UsePostgres(...).AddJobWorker&lt;ImportJob&gt;(...))</c> style
/// calls. Providers plug in through <see cref="IBilrostRelationalRegistrar"/> so this assembly
/// never references a database module, and telemetry through <see cref="IBilrostTelemetryConfigurer"/>
/// so it never references the telemetry module.
/// </summary>
public sealed class BilrostBuilder
{
    private readonly BatchOptions _options = new();
    private bool _relational;
    private bool _schemaOnStartup;
    private bool _coreRegistered;

    public BilrostBuilder(IServiceCollection services, IConfiguration? configuration = null)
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

    /// <summary>Bilrost options shared by all registrations (chunk size, context limit, schema).</summary>
    public BatchOptions Options => _options;

    /// <summary>Uses the in-memory job repository (no database, no schema).</summary>
    public BilrostBuilder UseInMemory()
    {
        Services.AddSingleton<InMemoryJobRepository>();
        Services.AddSingleton<IJobRepository>(sp => sp.GetRequiredService<InMemoryJobRepository>());
        Services.AddSingleton<IJobExplorer>(sp => sp.GetRequiredService<InMemoryJobRepository>());
        return this;
    }

    /// <summary>Registers a relational provider: connection factory, dialect, serializer, repository, explorer.</summary>
    public BilrostBuilder UseRelational(IBilrostRelationalRegistrar registrar, string connectionString, string schemaName = "bilrost")
    {
        ArgumentNullException.ThrowIfNull(registrar);
        ArgumentException.ThrowIfNullOrEmpty(connectionString);
        ArgumentException.ThrowIfNullOrEmpty(schemaName);
        registrar.Register(Services, connectionString, schemaName);
        _relational = true;
        return this;
    }

    /// <summary>Registers a relational provider from a connection source built by the caller: a pooled
    /// <see cref="DbDataSource"/> (an Aspire-managed <c>NpgsqlDataSource</c>, a <c>MySqlDataSource</c>,
    /// a test fixture). The provider keeps using that same source, so one pool serves the batch tables
    /// and the application queries.</summary>
    public BilrostBuilder UseRelational(IBilrostRelationalRegistrar registrar, DbDataSource dataSource, string schemaName = "bilrost")
    {
        ArgumentNullException.ThrowIfNull(registrar);
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentException.ThrowIfNullOrEmpty(schemaName);
        registrar.Register(Services, dataSource, schemaName);
        _relational = true;
        return this;
    }

    /// <summary>Generic form of <see cref="UseRelational(IBilrostRelationalRegistrar, string, string)"/>,
    /// AOT friendly: <c>x.UseRegistrar&lt;PostgresRelationalRegistrar&gt;(cs)</c>.</summary>
    public BilrostBuilder UseRegistrar<TRegistrar>(string connectionString, string schemaName = "bilrost")
        where TRegistrar : IBilrostRelationalRegistrar, new()
        => UseRelational(new TRegistrar(), connectionString, schemaName);

    /// <summary>Generic form of <see cref="UseRelational(IBilrostRelationalRegistrar, DbDataSource, string)"/>:
    /// <c>x.UseRegistrar&lt;PostgresRelationalRegistrar&gt;(dataSource)</c>.</summary>
    public BilrostBuilder UseRegistrar<TRegistrar>(DbDataSource dataSource, string schemaName = "bilrost")
        where TRegistrar : IBilrostRelationalRegistrar, new()
        => UseRelational(new TRegistrar(), dataSource, schemaName);

    /// <summary>Registers a relational provider from a connection source resolved at build time, so the
    /// batch tables share the pool the application already has (Aspire, keyed services, a fixture).</summary>
    public BilrostBuilder UseRelational(
        IBilrostRelationalRegistrar registrar,
        Func<IServiceProvider, DbDataSource> dataSourceFactory,
        string schemaName = "bilrost")
    {
        ArgumentNullException.ThrowIfNull(registrar);
        ArgumentNullException.ThrowIfNull(dataSourceFactory);
        ArgumentException.ThrowIfNullOrEmpty(schemaName);
        registrar.Register(Services, dataSourceFactory, schemaName);
        _relational = true;
        return this;
    }

    /// <summary>Default chunk size for steps built from the builder defaults.</summary>
    public BilrostBuilder UseChunkSize(int chunkSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(chunkSize);
        _options.DefaultChunkSize = chunkSize;
        return this;
    }

    /// <summary>Replaces the execution context serializer (default: source-generated JSON).</summary>
    public BilrostBuilder UseSerializer(IExecutionContextSerializer serializer)
    {
        ArgumentNullException.ThrowIfNull(serializer);
        Services.AddSingleton(serializer);
        return this;
    }

    /// <summary>Creates the batch schema at startup for a relational provider (idempotent DDL).</summary>
    public BilrostBuilder EnsureSchemaOnStartup(bool enabled = true)
    {
        _schemaOnStartup = enabled;
        return this;
    }

    /// <summary>Registers a job so it is reachable by name through <see cref="IJobOperator"/>.</summary>
    public BilrostBuilder AddJob<TJob>()
        where TJob : class, IJob
    {
        Services.AddSingleton<TJob>();
        Services.AddSingleton<IJob>(sp => sp.GetRequiredService<TJob>());
        return this;
    }

    /// <summary>Registers a job and a hosted service that launches it. When <c>runOnStartup</c> is
    /// false, the job is only registered and must be started through <see cref="IJobOperator"/>.</summary>
    public BilrostBuilder AddJobWorker<TJob>(string? parameters = null, bool runOnStartup = true)
        where TJob : class, IJob
    {
        AddJob<TJob>();
        Services.AddHostedService<BilrostJobWorker<TJob>>(
            sp => new BilrostJobWorker<TJob>(
                sp.GetRequiredService<IJobLauncher>(), sp.GetRequiredService<TJob>(), parameters, runOnStartup));
        return this;
    }

    /// <summary>Activates telemetry through the hook registered by the Bilrost.Telemetry module
    /// (via <c>AddBilrostTelemetry</c>). Throws when the module is not registered.</summary>
    public BilrostBuilder AddTelemetry()
    {
        IBilrostTelemetryConfigurer? configurer = null;
        for (int i = 0; i < Services.Count; i++)
        {
            if (Services[i].ServiceType == typeof(IBilrostTelemetryConfigurer)
                && Services[i].ImplementationInstance is IBilrostTelemetryConfigurer instance)
            {
                configurer = instance;
                break;
            }
        }

        if (configurer is null)
        {
            throw new InvalidOperationException(
                "AddTelemetry() needs the Bilrost.Telemetry module: call AddBilrostTelemetry() on the same " +
                "IServiceCollection before AddBilrost(...), or pass a configurer instance to AddTelemetry(configurer).");
        }

        configurer.Configure(Services);
        return this;
    }

    /// <summary>Activates telemetry with an explicit configurer instance.</summary>
    public BilrostBuilder AddTelemetry(IBilrostTelemetryConfigurer configurer)
    {
        ArgumentNullException.ThrowIfNull(configurer);
        configurer.Configure(Services);
        return this;
    }

    /// <summary>Adds a health check that probes the job store through <see cref="IJobExplorer"/>.</summary>
    public BilrostBuilder AddHealthCheck()
    {
        Services.AddHealthChecks().AddCheck<BilrostHealthCheck>("bilrost");
        return this;
    }

    /// <summary>Finishes registration: launcher, operator, registry, and optional schema initialization.
    /// Public so test harnesses and advanced hosts can register jobs on an already-configured
    /// <see cref="IServiceCollection"/> without re-running the whole builder pipeline.</summary>
    public void Finish()
    {
        if (!_coreRegistered)
        {
            Services.AddSingleton<BilrostJobRegistry>();
            Services.AddSingleton<IJobRegistry>(sp => sp.GetRequiredService<BilrostJobRegistry>());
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
                ServiceDescriptor.Singleton<IHostedService, BilrostSchemaInitializationService>());
        }
    }
}