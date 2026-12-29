using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Bifrost.Extensions.DependencyInjection;

/// <summary>
/// Health check named <c>bifrost</c> that probes the job store through <see cref="IJobExplorer"/>.
/// For relational providers, this opens a connection and runs one read, so an unreachable
/// database makes the application unhealthy; the in-memory store is always healthy.
/// </summary>
public sealed class BifrostHealthCheck : IHealthCheck
{
    private readonly IJobExplorer _explorer;

    public BifrostHealthCheck(IJobExplorer explorer)
    {
        ArgumentNullException.ThrowIfNull(explorer);
        _explorer = explorer;
    }

    /// <summary>Runs one store read and reports its outcome.</summary>
    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            int count = _explorer.GetLastStepExecutions().Count;
            return Task.FromResult(HealthCheckResult.Healthy($"Bifrost store reachable ({count} last step executions)."));
        }
        catch (Exception ex)
        {
            return Task.FromResult(HealthCheckResult.Unhealthy("Bifrost store is not reachable.", ex));
        }
    }
}
