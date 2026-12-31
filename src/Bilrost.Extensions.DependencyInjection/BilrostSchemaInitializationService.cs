using Bifrost.Data;

using Microsoft.Extensions.Hosting;

namespace Bifrost.Extensions.DependencyInjection;

/// <summary>
/// Hosted service that creates the batch schema before the first job runs, using the
/// idempotent DDL of the registered dialect. Registered only for a relational provider
/// when <see cref="BifrostBuilder.EnsureSchemaOnStartup"/> is enabled.
/// </summary>
public sealed class BifrostSchemaInitializationService : IHostedService
{
    private readonly BifrostSchemaInitializer _initializer;

    public BifrostSchemaInitializationService(BifrostSchemaInitializer initializer)
    {
        ArgumentNullException.ThrowIfNull(initializer);
        _initializer = initializer;
    }

    /// <summary>Creates schema, tables, and sequences if absent.</summary>
    public Task StartAsync(CancellationToken cancellationToken)
        => _initializer.EnsureSchemaAsync(cancellationToken).AsTask();

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}