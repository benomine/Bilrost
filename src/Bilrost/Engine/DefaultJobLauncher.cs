namespace Bilrost.Engine;

/// <summary>
/// Launches jobs: creates the <see cref="JobExecution"/> before running, refuses to launch
/// a job that is already running with the same parameters, and supports asynchronous
/// launch (<c>async = true</c> runs the job on the thread pool and returns the freshly
/// created execution immediately).
/// </summary>
public sealed class DefaultJobLauncher : IJobLauncher
{
    private readonly bool _async;

    /// <summary>Creates a launcher over a repository; <param>async</param> starts jobs fire-and-forget.</summary>
    public DefaultJobLauncher(IJobRepository repository, bool async = false)
    {
        ArgumentNullException.ThrowIfNull(repository);
        JobRepository = repository;
        _async = async;
    }

    /// <summary>The repository used to create and persist executions.</summary>
    public IJobRepository JobRepository { get; }

    /// <summary>Launches the job; returns the new execution (immediately when async).</summary>
    public async ValueTask<JobExecution> StartAsync(IJob job, JobParameters jobParameters, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(jobParameters);

        var instance = JobRepository.GetJobInstance(job.Name, jobParameters);
        if (instance is not null && JobRepository.IsJobRunning(instance, jobParameters))
        {
            throw new InvalidOperationException($"Job '{job.Name}' is already running with the same parameters.");
        }

        var execution = JobRepository.CreateJobExecution(job.Name, jobParameters, isRestart: false);
        execution.JobConfigurationLocation = job.JobConfigurationName;

        if (_async)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await job.StartAsync(execution, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    execution.AddFailureException(ex);
                    execution.Status = JobStatus.Failed;
                    execution.ExitStatus = ExitStatus.Failed.WithDescription(ex.Message);
                    execution.EndTime = DateTimeOffset.UtcNow;
                    execution.Active = false;
                    JobRepository.Update(execution);
                }
            }, CancellationToken.None);
            return execution;
        }

        return await job.StartAsync(execution, cancellationToken).ConfigureAwait(false);
    }
}