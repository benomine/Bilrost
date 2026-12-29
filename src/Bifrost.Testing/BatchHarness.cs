using Bifrost.Data;
using Bifrost.Engine;
using Bifrost.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bifrost.Testing;

/// <summary>
/// Self-contained Bifrost service provider for tests: registers the engine (in-memory or relational),
/// the jobs under test, and exposes the launcher / explorer / operator for assertions.
/// Built without a host, so schema initialization is explicit through <see cref="EnsureSchemaAsync"/>.
/// </summary>
public sealed class BatchHarness : IAsyncDisposable
{
    private ServiceProvider? _provider;

    private BatchHarness(IServiceCollection services)
    {
        Services = services;
    }

    /// <summary>The configured services. Use <see cref="GetProvider"/> to materialize them.</summary>
    public IServiceCollection Services { get; }

    /// <summary>Registers a job on the harness services. If the provider is already built
    /// (a fixture ran schema initialization), the cache is dropped so the job is visible.</summary>
    public BatchHarness RegisterJob<TJob>()
        where TJob : class, IJob
    {
        new BifrostBuilder(Services).AddJob<TJob>().Finish();
        _provider?.Dispose();
        _provider = null;
        return this;
    }

    /// <summary>Materializes the service provider (built once, cached).</summary>
    public IServiceProvider GetProvider()
    {
        if (_provider is null)
        {
            _provider = Services.BuildServiceProvider();
        }

        return _provider;
    }

    /// <summary>Job launcher from the provider.</summary>
    public IJobLauncher Launcher => GetProvider().GetRequiredService<IJobLauncher>();

    /// <summary>Read-side of the job store.</summary>
    public IJobExplorer Explorer => GetProvider().GetRequiredService<IJobExplorer>();

    /// <summary>Operations API (start by name, stop, restart).</summary>
    public IJobOperator Operator => GetProvider().GetRequiredService<IJobOperator>();

    /// <summary>Name-based job lookup.</summary>
    public IJobRegistry Registry => GetProvider().GetRequiredService<IJobRegistry>();

    /// <summary>Creates the batch schema (relational harnesses only; idempotent).</summary>
    public ValueTask EnsureSchemaAsync(CancellationToken cancellationToken = default)
    {
        BatchSchemaInitializer? initializer = GetProvider()
            .GetService<BatchSchemaInitializer>();
        if (initializer is null)
        {
            return ValueTask.CompletedTask;
        }

        return initializer.EnsureSchemaAsync(cancellationToken);
    }

    /// <summary>Drops then recreates the batch schema (isolation between test runs).</summary>
    public async ValueTask ResetSchemaAsync(CancellationToken cancellationToken = default)
    {
        BatchSchemaInitializer? initializer = GetProvider()
            .GetService<BatchSchemaInitializer>();
        if (initializer is null)
        {
            return;
        }

        await initializer.DropSchemaAsync(cancellationToken);
        await initializer.EnsureSchemaAsync(cancellationToken);
    }

    /// <summary>Runs a registered job by name and returns the persisted execution.</summary>
    public async Task<JobExecution> RunAsync(
        string jobName,
        JobParameters? parameters = null,
        CancellationToken cancellationToken = default)
    {
        IJob job = Registry.Get(jobName)
            ?? throw new InvalidOperationException($"No job named '{jobName}' is registered.");
        JobExecution execution = await Launcher.StartAsync(job, parameters ?? JobParameters.Empty, cancellationToken);
        // Relational explorers load steps separately, so the persisted job execution may carry
        // an empty step list; the live execution from the launcher is the complete view.
        JobExecution? persisted = Explorer.GetJobExecution(execution.Id);
        return persisted is not null && persisted.StepExecutions.Count > 0 ? persisted : execution;
    }

    /// <summary>Runs a registered job of type <typeparamref name="TJob"/>.</summary>
    public Task<JobExecution> RunAsync<TJob>(
        JobParameters? parameters = null,
        CancellationToken cancellationToken = default)
        where TJob : class, IJob
        => RunAsync(GetProvider().GetRequiredService<TJob>().Name, parameters, cancellationToken);

    /// <summary>In-memory harness (no database).</summary>
    public static BatchHarness InMemory(Action<BifrostBuilder>? configure = null)
    {
        IServiceCollection services = new ServiceCollection();
        services.AddBifrost(builder =>
        {
            builder.UseInMemory();
            configure?.Invoke(builder);
        });
        return new BatchHarness(services);
    }

    /// <summary>Relational harness for one provider registrar and connection string.</summary>
    public static BatchHarness Relational(
        IBifrostRelationalRegistrar registrar,
        string connectionString,
        string schemaName,
        Action<BifrostBuilder>? configure = null)
    {
        IServiceCollection services = new ServiceCollection();
        services.AddBifrost(builder =>
        {
            builder.UseRelational(registrar, connectionString, schemaName);
            configure?.Invoke(builder);
        });
        return new BatchHarness(services);
    }

    /// <summary>Generic form, AOT friendly: <c>Relational&lt;PostgresRelationalRegistrar&gt;(cs, "batch")</c>.</summary>
    public static BatchHarness Relational<TRegistrar>(
        string connectionString,
        string schemaName,
        Action<BifrostBuilder>? configure = null)
        where TRegistrar : IBifrostRelationalRegistrar, new()
        => Relational(new TRegistrar(), connectionString, schemaName, configure);

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
            _provider = null;
        }
    }
}
