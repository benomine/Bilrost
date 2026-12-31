namespace Bifrost.Engine;

/// <summary>
/// In-memory job repository: implements the write side (<see cref="IJobRepository"/>),
/// the read side (<see cref="IJobExplorer"/>) and the job registry
/// (<see cref="IJobRegistry"/>). Job instances are keyed by job name +
/// <see cref="JobParameters.Signature"/>, so launching with identical parameters reuses
/// the instance and restart resumes from completed steps. Positive ids come from
/// <see cref="System.Threading.Interlocked"/>; every <c>Update</c> stores a context
/// snapshot and bumps <see cref="SnapshotCount"/>. All operations are guarded by a lock,
/// making the repository safe for parallel split branches.
/// </summary>
public sealed class InMemoryJobRepository : IJobRepository, IJobExplorer, IJobRegistry
{
    private readonly Lock _gate = new();
    private long _jobInstanceId;
    private long _jobExecutionId;
    private long _stepExecutionId;
    private int _snapshotCount;
    private readonly Dictionary<string, JobInstance> _instances = new();
    private readonly Dictionary<long, JobExecution> _jobExecutions = new();
    private readonly Dictionary<long, StepExecution> _stepExecutions = new();
    private readonly Dictionary<long, ExecutionContext> _jobContexts = new();
    private readonly Dictionary<long, ExecutionContext> _stepContexts = new();
    private readonly Dictionary<string, IJob> _jobs = new();

    /// <summary>Number of persisted context snapshots (job and step updates).</summary>
    public int SnapshotCount => Volatile.Read(ref _snapshotCount);

    /// <summary>Registers a job so the operator can find it by name.</summary>
    public void Register(IJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        lock (_gate)
        {
            _jobs[job.Name] = job;
        }
    }

    /// <summary>Finds a registered job by name.</summary>
    public IJob? Get(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        lock (_gate)
        {
            return _jobs.TryGetValue(name, out var job) ? job : null;
        }
    }

    /// <summary>Registered job names, sorted.</summary>
    public IReadOnlyList<string> Names
    {
        get
        {
            lock (_gate)
            {
                var names = new List<string>(_jobs.Keys);
                names.Sort(StringComparer.Ordinal);
                return names;
            }
        }
    }

    /// <summary>Creates a new execution; the instance is created on first launch and
    /// reused for identical parameters (restart key).</summary>
    public JobExecution CreateJobExecution(string jobName, JobParameters jobParameters, bool isRestart)
    {
        ArgumentException.ThrowIfNullOrEmpty(jobName);
        ArgumentNullException.ThrowIfNull(jobParameters);
        lock (_gate)
        {
            var instanceKey = jobName + "|" + jobParameters.Signature();
            if (!_instances.TryGetValue(instanceKey, out var instance))
            {
                instance = new JobInstance(Interlocked.Increment(ref _jobInstanceId), jobName, jobParameters.Signature())
                {
                    JobParameters = jobParameters,
                };
                _instances[instanceKey] = instance;
            }

            var execution = new JobExecution(Interlocked.Increment(ref _jobExecutionId), instance, jobName);
            _jobExecutions[execution.Id] = execution;
            _jobContexts[execution.Id] = execution.ExecutionContext.Snapshot();
            return execution;
        }
    }

    /// <summary>Creates a step execution and attaches it to the job execution.</summary>
    public StepExecution CreateStepExecution(JobExecution jobExecution, StepConfiguration configuration, bool isRestart)
    {
        ArgumentNullException.ThrowIfNull(jobExecution);
        ArgumentNullException.ThrowIfNull(configuration);
        lock (_gate)
        {
            var stepExecution = jobExecution.CreateStepExecution(configuration);
            stepExecution.Id = Interlocked.Increment(ref _stepExecutionId);
            _stepExecutions[stepExecution.Id] = stepExecution;
            _stepContexts[stepExecution.Id] = stepExecution.ExecutionContext.Snapshot();
            return stepExecution;
        }
    }

    /// <summary>Persist a job execution: refreshes LastUpdated and snapshots its context.</summary>
    public void Update(JobExecution execution)
    {
        ArgumentNullException.ThrowIfNull(execution);
        lock (_gate)
        {
            execution.LastUpdated = DateTimeOffset.UtcNow;
            _jobContexts[execution.Id] = execution.ExecutionContext.Snapshot();
            _snapshotCount++;
        }
    }

    /// <summary>Persist a step execution: refreshes LastUpdated and snapshots its context.</summary>
    public void Update(StepExecution execution)
    {
        ArgumentNullException.ThrowIfNull(execution);
        lock (_gate)
        {
            execution.LastUpdated = DateTimeOffset.UtcNow;
            _stepContexts[execution.Id] = execution.ExecutionContext.Snapshot();
            _snapshotCount++;
        }
    }

    /// <summary>Returns a writable copy of the last persisted context for the job instance.</summary>
    public ExecutionContext GetJobExecutionContext(string jobName, JobParameters jobParameters)
    {
        ArgumentException.ThrowIfNullOrEmpty(jobName);
        ArgumentNullException.ThrowIfNull(jobParameters);
        lock (_gate)
        {
            var instance = FindInstance(jobName, jobParameters);
            if (instance is null)
            {
                return new ExecutionContext();
            }

            var lastId = LastExecutionId(instance);
            return lastId >= 0 && _jobContexts.TryGetValue(lastId, out var context) ? context.Snapshot() : new ExecutionContext();
        }
    }

    /// <summary>Returns a writable copy of the persisted context of a step execution.</summary>
    public ExecutionContext GetStepExecutionContext(StepExecution execution)
    {
        ArgumentNullException.ThrowIfNull(execution);
        lock (_gate)
        {
            return _stepContexts.TryGetValue(execution.Id, out var context)
                ? context.Snapshot()
                : execution.ExecutionContext.Snapshot();
        }
    }

    /// <summary>Is the last execution of this instance Completed?</summary>
    public bool IsJobComplete(JobInstance instance, JobParameters jobParameters)
    {
        ArgumentNullException.ThrowIfNull(instance);
        lock (_gate)
        {
            foreach (var execution in _jobExecutions.Values)
            {
                if (execution.JobInstance.Id == instance.Id && execution.Status == JobStatus.Completed)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Is an execution of this instance currently running?</summary>
    public bool IsJobRunning(JobInstance instance, JobParameters jobParameters)
    {
        ArgumentNullException.ThrowIfNull(instance);
        lock (_gate)
        {
            foreach (var execution in _jobExecutions.Values)
            {
                if (execution.JobInstance.Id == instance.Id && execution.Status == JobStatus.Running && execution.Active)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Is this step execution Completed?</summary>
    public bool IsStepComplete(StepExecution execution)
    {
        ArgumentNullException.ThrowIfNull(execution);
        return execution.Status == StepStatus.Completed;
    }

    /// <summary>Finds the instance for name + parameters, null if never launched.</summary>
    public JobInstance? GetJobInstance(string jobName, JobParameters jobParameters)
    {
        ArgumentException.ThrowIfNullOrEmpty(jobName);
        ArgumentNullException.ThrowIfNull(jobParameters);
        lock (_gate)
        {
            return FindInstance(jobName, jobParameters);
        }
    }

    /// <summary>The most recent earlier step execution of the same step, on the same
    /// job instance and the same parameters; null on first run.</summary>
    public StepExecution? GetLastStepExecution(StepExecution current)
    {
        ArgumentNullException.ThrowIfNull(current);
        lock (_gate)
        {
            StepExecution? best = null;
            foreach (var stepExecution in _stepExecutions.Values)
            {
                if (stepExecution.Id == current.Id)
                {
                    continue;
                }

                if (stepExecution.JobExecution.JobInstance.Id != current.JobExecution.JobInstance.Id)
                {
                    continue;
                }

                if (!stepExecution.StepConfiguration.IsJobNameMatch(current.StepConfiguration))
                {
                    continue;
                }

                if (!stepExecution.JobExecution.JobParameters.Equals(current.JobExecution.JobParameters))
                {
                    continue;
                }

                if (best is null || stepExecution.Id > best.Id)
                {
                    best = stepExecution;
                }
            }

            return best;
        }
    }

    /// <summary>Reads one job execution by id.</summary>
    public JobExecution? GetJobExecution(long id)
    {
        lock (_gate)
        {
            return _jobExecutions.TryGetValue(id, out var execution) ? execution : null;
        }
    }

    /// <summary>Pages job instances, most recent first.</summary>
    public IReadOnlyList<JobInstance> GetJobInstances(string jobName, int offset, int limit)
    {
        ArgumentException.ThrowIfNullOrEmpty(jobName);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        lock (_gate)
        {
            var matches = new List<JobInstance>();
            foreach (var instance in _instances.Values)
            {
                if (instance.JobName == jobName)
                {
                    matches.Add(instance);
                }
            }

            matches.Sort((a, b) => b.Id.CompareTo(a.Id));
            var result = new List<JobInstance>();
            for (int i = offset; i < matches.Count && result.Count < limit; i++)
            {
                result.Add(matches[i]);
            }

            return result;
        }
    }

    /// <summary>All executions of one instance, oldest first.</summary>
    public IReadOnlyList<JobExecution> GetJobExecutionsForJob(JobInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        lock (_gate)
        {
            var result = new List<JobExecution>();
            foreach (var execution in _jobExecutions.Values)
            {
                if (execution.JobInstance.Id == instance.Id)
                {
                    result.Add(execution);
                }
            }

            result.Sort((a, b) => a.Id.CompareTo(b.Id));
            return result;
        }
    }

    /// <summary>All step executions of one job execution, oldest first.</summary>
    public IReadOnlyList<StepExecution> GetStepExecutions(long jobExecutionId)
    {
        lock (_gate)
        {
            var result = new List<StepExecution>();
            foreach (var stepExecution in _stepExecutions.Values)
            {
                if (stepExecution.JobExecution.Id == jobExecutionId)
                {
                    result.Add(stepExecution);
                }
            }

            result.Sort((a, b) => a.Id.CompareTo(b.Id));
            return result;
        }
    }

    /// <summary>Number of instances of a job.</summary>
    public int GetJobInstanceCount(string jobName)
    {
        ArgumentException.ThrowIfNullOrEmpty(jobName);
        lock (_gate)
        {
            var count = 0;
            foreach (var instance in _instances.Values)
            {
                if (instance.JobName == jobName)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>The most recent execution of each step name, oldest-first by id.</summary>
    public IReadOnlyList<StepExecution> GetLastStepExecutions()
    {
        lock (_gate)
        {
            var latest = new Dictionary<string, StepExecution>();
            foreach (var stepExecution in _stepExecutions.Values)
            {
                if (!latest.TryGetValue(stepExecution.StepName, out var current) || stepExecution.Id > current.Id)
                {
                    latest[stepExecution.StepName] = stepExecution;
                }
            }

            var result = new List<StepExecution>(latest.Values);
            result.Sort((a, b) => a.Id.CompareTo(b.Id));
            return result;
        }
    }

    private JobInstance? FindInstance(string jobName, JobParameters jobParameters)
    {
        var key = jobName + "|" + jobParameters.Signature();
        return _instances.TryGetValue(key, out var instance) ? instance : null;
    }

    private long LastExecutionId(JobInstance instance)
    {
        long id = -1;
        foreach (var execution in _jobExecutions.Values)
        {
            if (execution.JobInstance.Id == instance.Id && execution.Id > id)
            {
                id = execution.Id;
            }
        }

        return id;
    }
}