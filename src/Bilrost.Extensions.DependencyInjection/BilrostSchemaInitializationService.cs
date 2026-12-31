using Bilrost.Data;

using Microsoft.Extensions.Hosting;

namespace Bilrost.Extensions.DependencyInjection;

/// <summary>
/// Hosted service that creates the batch schema before the first job runs, using the
/// idempotent DDL of the registered dialect. Registered only for a relational provider
/// when <see cref="BilrostBuilder.EnsureSchemaOnStartup"/> is enabled.
/// </summary>
public sealed class BilrostSchemaInitializationService : IHostedService
{
    private readonly BilrostSchemaInitializer _initializer;

    public BilrostSchemaInitializationService(BilrostSchemaInitializer initializer)
    {
        ArgumentNullException.ThrowIfNull(initializer);
        _initializer = initializer;
    }

    /// <summary>Creates schema, tables, and sequences if absent.</summary>
    public Task StartAsync(CancellationToken cancellationToken)
        => _initializer.EnsureSchemaAsync(cancellationToken).AsTask();

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}