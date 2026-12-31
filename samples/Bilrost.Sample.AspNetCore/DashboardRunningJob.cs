namespace Bilrost.Sample.AspNetCore;

public sealed class DashboardRunningJob(IJobRepository repository) : IJob
{
    public string Name => "dashboard-running-demo";

    public string JobConfigurationName => Name;

    public IJobParametersIncrementer? RunIncrementer => null;

    public bool Restartable => false;

    public async ValueTask<JobExecution> StartAsync(
        JobExecution jobExecution,
        CancellationToken cancellationToken)
    {
        jobExecution.Status = JobStatus.Running;
        jobExecution.ExitStatus = ExitStatus.Running;
        jobExecution.StartTime = DateTimeOffset.UtcNow;
        jobExecution.LastUpdated = jobExecution.StartTime;
        jobExecution.Active = true;
        repository.Update(jobExecution);

        try
        {
            await Task.Delay(TimeSpan.FromMinutes(10), cancellationToken);
            jobExecution.Status = JobStatus.Completed;
            jobExecution.ExitStatus = ExitStatus.Completed;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            jobExecution.Status = JobStatus.Completed;
            jobExecution.ExitStatus = ExitStatus.Stopped;
        }

        jobExecution.EndTime = DateTimeOffset.UtcNow;
        jobExecution.LastUpdated = jobExecution.EndTime;
        jobExecution.Active = false;
        repository.Update(jobExecution);
        return jobExecution;
    }
}