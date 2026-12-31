namespace Bilrost;

/// <summary>A unique (job name, identifying parameters) pair. The job key is the parameter signature.</summary>
public sealed record JobInstance(long Id, string JobName, string JobKey)
{
    public JobParameters? JobParameters { get; init; }
}

/// <summary>Static configuration of a step, needed by the repository to create a step execution.</summary>
public sealed record StepConfiguration(string StepName, string JobName, JobParameters JobParameters, int JobId, string JobConfigurationName = "")
{
    public bool IsJobNameMatch(StepConfiguration other) => StepName == other.StepName && JobName == other.JobName;
}

/// <summary>Runtime metrics of a step: counters, timings, and chunk/rollback bookkeeping.</summary>
public sealed class StepMetrics
{
    public long FilteredCount { get; set; }
    public long WriteSkips { get; set; }
    public long ReadSkips { get; set; }
    public long ProcessSkips { get; set; }
    public long Rollbacks { get; set; }
    public long Commits { get; set; }
    public long ItemReaderCount { get; set; }
    public TimeSpan EstimatedRemainingTime { get; set; }
    public long EstimatedTotalItems { get; set; }
    public System.Diagnostics.Stopwatch? Stopwatch { get; set; }
}

/// <summary>A job execution: one run of a job with its parameters, status, and step executions.</summary>
public sealed class JobExecution
{
    private readonly List<StepExecution> _stepExecutions;

    public JobExecution(long id, JobInstance jobInstance, string jobConfigurationName = "")
    {
        Id = id;
        JobInstance = jobInstance;
        JobConfigurationName = jobConfigurationName;
        JobParameters = jobInstance.JobParameters ?? JobParameters.Empty;
        _stepExecutions = new List<StepExecution>();
        ExecutionContext = new ExecutionContext();
        Status = JobStatus.Running;
        ExitStatus = ExitStatus.Running;
        CreateTime = DateTimeOffset.UtcNow;
        Active = true;
        FailureExceptions = new List<string>();
    }

    public long Id { get; set; }
    public JobInstance JobInstance { get; }
    public JobParameters JobParameters { get; }
    public string JobConfigurationName { get; }
    public JobStatus Status { get; set; }
    public ExitStatus ExitStatus { get; set; }
    public DateTimeOffset? StartTime { get; set; }
    public DateTimeOffset? EndTime { get; set; }
    public DateTimeOffset? CreateTime { get; set; }
    public DateTimeOffset? LastUpdated { get; set; }
    public ExecutionContext ExecutionContext { get; set; }
    public bool Active { get; set; }
    public string? JobConfigurationLocation { get; set; }

    public List<string> FailureExceptions { get; }

    public IReadOnlyList<StepExecution> StepExecutions => _stepExecutions;

    public StepExecution CreateStepExecution(StepConfiguration configuration)
    {
        var execution = new StepExecution(new StepExecutionId(), this, configuration);
        _stepExecutions.Add(execution);
        return execution;
    }

    public void RemoveStepExecution(StepExecution stepExecution) => _stepExecutions.Remove(stepExecution);

    public bool IsRunning => Status == JobStatus.Running;
    public bool IsCompleted => Status == JobStatus.Completed;
    public bool IsFailed => Status == JobStatus.Failed;

    /// <summary>Stop request honoured cooperatively by the running step loop.</summary>
    public bool StopRequested { get; set; }

    public void AddFailureException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        FailureExceptions.Add(exception.GetType().FullName + ": " + exception.Message);
    }

    public void AddFailureException(string message) => FailureExceptions.Add(message);

    /// <summary>Derives the job exit status from a step exit status, the Spring "derive" rule.</summary>
    public void DeriveExitStatus(ExitStatus stepExitStatus) => ExitStatus = ExitStatus.Derive(stepExitStatus);
}

/// <summary>Token id for step executions created before persistence assigns a real id.</summary>
public readonly struct StepExecutionId
{
    private static long _next = -1L;

    public long Value { get; }

    public StepExecutionId(long value = 0) => Value = value;

    /// <summary>Negative ids mark step executions not yet flushed to the repository.</summary>
    public static StepExecutionId Next()
    {
        var id = Interlocked.Decrement(ref _next);
        return new StepExecutionId(id);
    }
}

/// <summary>One execution of a step, including counters and its persisted execution context.</summary>
public sealed class StepExecution
{
    public StepExecution(StepExecutionId id, JobExecution jobExecution, StepConfiguration configuration)
    {
        Id = id.Value;
        JobExecution = jobExecution;
        StepConfiguration = configuration;
        StepName = configuration.StepName;
        ExecutionContext = new ExecutionContext();
        Status = StepStatus.Running;
        ExitStatus = ExitStatus.Running;
        Metrics = new StepMetrics();
        LastUpdated = DateTimeOffset.UtcNow;
        JobId = configuration.JobId;
    }

    /// <summary>Negative while the step has not been inserted; set by the repository on first save.</summary>
    public long Id { get; set; }

    public JobExecution JobExecution { get; }
    public StepConfiguration StepConfiguration { get; }
    public string StepName { get; }
    public int JobId { get; }
    public JobParameters JobParameters => JobExecution.JobParameters;
    public StepStatus Status { get; set; }
    public ExitStatus ExitStatus { get; set; }
    public DateTimeOffset? StartTime { get; set; }
    public DateTimeOffset? EndTime { get; set; }
    public DateTimeOffset? LastUpdated { get; set; }
    public ExecutionContext ExecutionContext { get; set; }
    public StepMetrics Metrics { get; }

    public int ReadCount { get; set; }
    public int WriteCount { get; set; }
    public int FilterCount { get; set; }
    public int CommitCount { get; set; }
    public int ReadSkipCount { get; set; }
    public int WriteSkipCount { get; set; }
    public int ProcessSkipCount { get; set; }
    public int RollbackCount { get; set; }
    public int ExitCount { get; set; }

    public bool IsRunning => Status == StepStatus.Running;
    public bool IsTerminate => ExitStatus.IsFailed;

    public void SetRunning()
    {
        Status = StepStatus.Running;
        ExitStatus = ExitStatus.Running;
    }

    public void IncrementCommitCount() => CommitCount++;
    public void IncrementReadCount() => ReadCount++;
    public void IncrementWriteCount(int count) => WriteCount += count;
    public void IncrementFilterCount() => FilterCount++;
    public void IncrementRollbackCount() => RollbackCount++;
    public void IncrementReadSkipCount() => ReadSkipCount++;
    public void IncrementWriteSkipCount() => WriteSkipCount++;
    public void IncrementProcessSkipCount() => ProcessSkipCount++;

    public Duration Duration
    {
        get
        {
            if (StartTime is null)
            {
                return Duration.Zero;
            }

            var end = EndTime ?? DateTimeOffset.UtcNow;
            return Duration.FromTimeSpan(end - StartTime.Value);
        }
    }
}

/// <summary>Duration helper: Spring Batch exposes duration as milliseconds.</summary>
public readonly struct Duration
{
    public Duration(long milliseconds) => Milliseconds = milliseconds;
    public static Duration Zero { get; } = new(0L);
    public static Duration FromTimeSpan(TimeSpan span) => new((long)span.TotalMilliseconds);
    public long Milliseconds { get; }
    public TimeSpan ToTimeSpan() => TimeSpan.FromMilliseconds(Milliseconds);
    public override string ToString() => ToTimeSpan().ToString();
}