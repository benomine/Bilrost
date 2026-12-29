using Microsoft.Extensions.Hosting;

namespace Bifrost.Extensions.DependencyInjection;

/// <summary>
/// Hosted service that launches one job through <see cref="IJobLauncher"/>. When
/// <c>runOnStartup</c> is false, the job is registered and can be started through
/// <see cref="IJobOperator"/> instead.
/// </summary>
public sealed class BifrostJobWorker<TJob> : IHostedService
    where TJob : class, IJob
{
    private readonly IJobLauncher _launcher;
    private readonly TJob _job;
    private readonly JobParameters _parameters;
    private readonly bool _runOnStartup;

    public BifrostJobWorker(IJobLauncher launcher, TJob job, string? parameters, bool runOnStartup)
    {
        ArgumentNullException.ThrowIfNull(launcher);
        ArgumentNullException.ThrowIfNull(job);
        _launcher = launcher;
        _job = job;
        _parameters = BifrostJobParameters.Parse(parameters);
        _runOnStartup = runOnStartup;
    }

    /// <summary>Launches the job when startup execution is enabled.</summary>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_runOnStartup)
        {
            return Task.CompletedTask;
        }

        return _launcher.StartAsync(_job, _parameters, cancellationToken).AsTask();
    }

    /// <summary>No forced stop: a running execution finishes on its own (chunk commits, step limits).</summary>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
