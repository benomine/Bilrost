namespace Bilrost.Engine;

/// <summary>
/// Job operations over the registry, launcher and explorer:
/// start (with incrementer when no parameters are given), stop (cooperative
/// <see cref="JobExecution.StopRequested"/>), restart (new execution with the same
/// parameters, so the same job instance is reused and completed steps are skipped),
/// and read queries for instances, executions, step executions and parameters.
/// </summary>
public sealed class DefaultJobOperator : IJobOperator
{
    /// <summary>Creates an operator.</summary>
    public DefaultJobOperator(IJobRegistry registry, IJobLauncher launcher, IJobExplorer explorer)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(launcher);
        ArgumentNullException.ThrowIfNull(explorer);
        Registry = registry;
        Launcher = launcher;
        Explorer = explorer;
    }

    /// <summary>Where jobs are looked up by name.</summary>
    public IJobRegistry Registry { get; }

    /// <summary>The launcher used to start jobs.</summary>
    public IJobLauncher Launcher { get; }

    /// <summary>The read side of the repository.</summary>
    public IJobExplorer Explorer { get; }

    /// <summary>Starts a job. With no parameters, the incrementer is applied to the
    /// parameters of the last execution; a first run uses empty parameters.</summary>
    public async ValueTask<long> StartAsync(string jobName, JobParameters? jobParameters, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(jobName);
        var job = Registry.Get(jobName) ?? throw new InvalidOperationException($"Job '{jobName}' is not registered.");
        var parameters = jobParameters;
        if (parameters is null)
        {
            JobParameters? last = null;
            var instances = Explorer.GetJobInstances(jobName, 0, 1);
            if (instances.Count > 0)
            {
                var executions = Explorer.GetJobExecutionsForJob(instances[0]);
                if (executions.Count > 0)
                {
                    last = executions[executions.Count - 1].JobParameters;
                }
            }

            parameters = job.RunIncrementer?.Next(last) ?? JobParameters.Empty;
        }

        var execution = await Launcher.StartAsync(job, parameters, cancellationToken).ConfigureAwait(false);
        return execution.Id;
    }

    /// <summary>Marks a running execution to stop cooperatively.</summary>
    public ValueTask<bool> StopAsync(long jobExecutionId, CancellationToken cancellationToken)
    {
        var execution = Explorer.GetJobExecution(jobExecutionId);
        if (execution is null)
        {
            return new ValueTask<bool>(false);
        }

        execution.StopRequested = true;
        Launcher.JobRepository.Update(execution);
        return new ValueTask<bool>(true);
    }

    /// <summary>Restarts a job from a failed execution: same parameters, same instance,
    /// completed steps skipped by the runner's last-execution check.</summary>
    public async ValueTask<long> RestartAsync(long jobExecutionId, CancellationToken cancellationToken)
    {
        var execution = Explorer.GetJobExecution(jobExecutionId)
            ?? throw new InvalidOperationException($"Job execution {jobExecutionId.ToString(System.Globalization.CultureInfo.InvariantCulture)} was not found.");
        var job = Registry.Get(execution.JobInstance.JobName)
            ?? throw new InvalidOperationException($"Job '{execution.JobInstance.JobName}' is not registered.");
        if (!job.Restartable)
        {
            throw new InvalidOperationException($"Job '{job.Name}' is not restartable.");
        }

        var restarted = await Launcher.StartAsync(job, execution.JobParameters, cancellationToken).ConfigureAwait(false);
        return restarted.Id;
    }

    /// <summary>Reads one job execution.</summary>
    public ValueTask<JobExecution?> GetExecutionAsync(long jobExecutionId, CancellationToken cancellationToken)
    {
        return new ValueTask<JobExecution?>(Explorer.GetJobExecution(jobExecutionId));
    }

    /// <summary>Pages job instances by most recent first.</summary>
    public ValueTask<IReadOnlyList<JobInstance>> GetJobInstancesAsync(string jobName, int offset, int limit, CancellationToken cancellationToken)
    {
        return new ValueTask<IReadOnlyList<JobInstance>>(Explorer.GetJobInstances(jobName, offset, limit));
    }

    /// <summary>Lists all executions of all instances of a job.</summary>
    public ValueTask<IReadOnlyList<JobExecution>> GetExecutionsForJobAsync(string jobName, CancellationToken cancellationToken)
    {
        var result = new List<JobExecution>();
        const int pageSize = 100;
        var offset = 0;
        while (true)
        {
            var instances = Explorer.GetJobInstances(jobName, offset, pageSize);
            if (instances.Count == 0)
            {
                break;
            }

            for (int i = 0; i < instances.Count; i++)
            {
                var executions = Explorer.GetJobExecutionsForJob(instances[i]);
                for (int j = 0; j < executions.Count; j++)
                {
                    result.Add(executions[j]);
                }
            }

            if (instances.Count < pageSize)
            {
                break;
            }

            offset += pageSize;
        }

        return new ValueTask<IReadOnlyList<JobExecution>>(result);
    }

    /// <summary>Lists step executions of a job execution.</summary>
    public ValueTask<IReadOnlyList<StepExecution>> GetStepExecutionsAsync(long jobExecutionId, CancellationToken cancellationToken)
    {
        return new ValueTask<IReadOnlyList<StepExecution>>(Explorer.GetStepExecutions(jobExecutionId));
    }

    /// <summary>Reads the parameters of an execution.</summary>
    public ValueTask<JobParameters> GetParametersForExecutionAsync(long jobExecutionId, CancellationToken cancellationToken)
    {
        return new ValueTask<JobParameters>(Explorer.GetJobExecution(jobExecutionId)?.JobParameters ?? JobParameters.Empty);
    }

    /// <summary>Is the execution currently running?</summary>
    public ValueTask<bool> IsRunningAsync(long jobExecutionId, CancellationToken cancellationToken)
    {
        return new ValueTask<bool>(Explorer.GetJobExecution(jobExecutionId) is { IsRunning: true });
    }
}