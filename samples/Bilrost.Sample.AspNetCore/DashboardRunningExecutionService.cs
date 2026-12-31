using Bilrost;

namespace Bilrost.Sample.AspNetCore;

public sealed class DashboardRunningExecutionService(IJobOperator jobOperator) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var parameters = new JobParametersBuilder()
            .AddLong("run.id", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
            .ToJobParameters();

        await jobOperator.StartAsync("dashboard-running-demo", parameters, stoppingToken);
    }
}