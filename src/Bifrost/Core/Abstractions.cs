namespace Bifrost;

/// <summary>A step: the unit of chunk-oriented processing. Implementations mutate the given
/// <see cref="StepExecution"/> (status, counters, exit status) and return it.</summary>
public interface IStep
{
    string Name { get; }
    ValueTask<StepExecution> StartAsync(StepExecution stepExecution, CancellationToken cancellationToken);
}

/// <summary>A job: a named sequence of steps, flows, and decisions.</summary>
public interface IJob
{
    string Name { get; }

    /// <summary>Location/key used by the job repository to identify the job definition.</summary>
    string JobConfigurationName { get; }

    /// <summary>Incrementer applied when launching without parameters (repeat runs).</summary>
    IJobParametersIncrementer? RunIncrementer { get; }

    /// <summary>Runs the job against the supplied execution, mutating it.</summary>
    ValueTask<JobExecution> StartAsync(JobExecution jobExecution, CancellationToken cancellationToken);

    /// <summary>When false, a failed job cannot be restarted from a checkpoint.</summary>
    bool Restartable { get; }
}

/// <summary>A flow of steps/flows with control semantics (next, split, decision, switch, while).</summary>
public interface IFlow
{
    string Id { get; }
    ValueTask<JobExecution> StartAsync(JobExecution jobExecution, CancellationToken cancellationToken);
}

/// <summary>Creates executions and persists progress. The single write-side of the job repository.</summary>
public interface IJobRepository
{
    JobExecution CreateJobExecution(string jobName, JobParameters jobParameters, bool isRestart);
    StepExecution CreateStepExecution(JobExecution jobExecution, StepConfiguration configuration, bool isRestart);
    void Update(JobExecution execution);
    void Update(StepExecution execution);
    ExecutionContext GetJobExecutionContext(string jobName, JobParameters jobParameters);
    ExecutionContext GetStepExecutionContext(StepExecution execution);
    bool IsJobComplete(JobInstance instance, JobParameters jobParameters);
    bool IsJobRunning(JobInstance instance, JobParameters jobParameters);
    bool IsStepComplete(StepExecution execution);
    JobInstance? GetJobInstance(string jobName, JobParameters jobParameters);
    StepExecution? GetLastStepExecution(StepExecution current);
}

/// <summary>Read-side of the job repository: queries over persisted executions.</summary>
public interface IJobExplorer
{
    JobExecution? GetJobExecution(long id);
    JobInstance? GetJobInstance(string jobName, JobParameters jobParameters);
    /// <summary>Returns a page of job instances, ordered newest first.</summary>
    IReadOnlyList<JobInstance> GetJobInstances(string jobName, int offset, int limit);
    IReadOnlyList<JobExecution> GetJobExecutionsForJob(JobInstance instance);
    IReadOnlyList<StepExecution> GetStepExecutions(long jobExecutionId);
    int GetJobInstanceCount(string jobName);
    IReadOnlyList<StepExecution> GetLastStepExecutions();
}

/// <summary>Launches a job. Default is synchronous on the caller thread; async variants
/// hand the launch to the thread pool so a caller can return immediately.</summary>
public interface IJobLauncher
{
    IJobRepository JobRepository { get; }
    ValueTask<JobExecution> StartAsync(IJob job, JobParameters jobParameters, CancellationToken cancellationToken);
}

/// <summary>Name-based job lookup, used by the job operator.</summary>
public interface IJobRegistry
{
    IJob? Get(string name);
    IReadOnlyList<string> Names { get; }
}

/// <summary>Operations API: start by name, stop a running execution, restart from a checkpoint.</summary>
public interface IJobOperator
{
    ValueTask<long> StartAsync(string jobName, JobParameters? jobParameters, CancellationToken cancellationToken);
    ValueTask<bool> StopAsync(long jobExecutionId, CancellationToken cancellationToken);
    ValueTask<long> RestartAsync(long jobExecutionId, CancellationToken cancellationToken);
    ValueTask<JobExecution?> GetExecutionAsync(long jobExecutionId, CancellationToken cancellationToken);
    ValueTask<IReadOnlyList<JobInstance>> GetJobInstancesAsync(string jobName, int offset, int limit, CancellationToken cancellationToken);
    ValueTask<IReadOnlyList<JobExecution>> GetExecutionsForJobAsync(string jobName, CancellationToken cancellationToken);
    ValueTask<IReadOnlyList<StepExecution>> GetStepExecutionsAsync(long jobExecutionId, CancellationToken cancellationToken);
    ValueTask<JobParameters> GetParametersForExecutionAsync(long jobExecutionId, CancellationToken cancellationToken);
    ValueTask<bool> IsRunningAsync(long jobExecutionId, CancellationToken cancellationToken);
}