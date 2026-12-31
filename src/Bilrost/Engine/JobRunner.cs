namespace Bilrost.Engine;

/// <summary>
/// Runs a job: a sequence of steps (plain steps and flow-as-step adapters). Each step
/// gets a fresh <see cref="StepExecution"/> from the repository; the job's exit status is
/// derived after every step. A failed step marks the job Failed and stops the sequence;
/// <see cref="JobExecution.StopRequested"/> stops cleanly with a Stopped exit status.
/// Restart: steps whose last execution is Completed are skipped by
/// <see cref="IJobRepository.GetLastStepExecution"/>.
/// </summary>
public sealed class JobRunner : IJob
{
    private readonly IReadOnlyList<IStep> _steps;
    private readonly IJobRepository _repository;
    private readonly IJobExecutionListener? _listener;

    /// <summary>Creates a job runner.</summary>
    public JobRunner(
        string name,
        IReadOnlyList<IStep> steps,
        IJobRepository repository,
        IJobParametersIncrementer? runIncrementer = null,
        IJobExecutionListener? listener = null,
        bool restartable = true)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(repository);
        Name = name;
        _steps = steps;
        _repository = repository;
        RunIncrementer = runIncrementer;
        _listener = listener;
        Restartable = restartable;
    }

    /// <summary>The job name.</summary>
    public string Name { get; }

    /// <summary>The repository job key; the job name is used as configuration name.</summary>
    public string JobConfigurationName => Name;

    /// <summary>The incrementer applied on parameter-less launches.</summary>
    public IJobParametersIncrementer? RunIncrementer { get; }

    /// <summary>Whether a failed job can be restarted from a checkpoint.</summary>
    public bool Restartable { get; }

    /// <summary>Runs all steps against <paramref name="jobExecution"/>, mutating it.</summary>
    public async ValueTask<JobExecution> StartAsync(JobExecution jobExecution, CancellationToken cancellationToken)
    {
        if (_listener is not null)
        {
            await _listener.BeforeJobAsync(jobExecution, cancellationToken).ConfigureAwait(false);
        }

        jobExecution.Status = JobStatus.Running;
        jobExecution.ExitStatus = ExitStatus.Running;
        jobExecution.StartTime = DateTimeOffset.UtcNow;
        _repository.Update(jobExecution);

        var activity = BilrostInstruments.StartJob(jobExecution);
        var failed = false;
        var stopped = false;

        for (int i = 0; i < _steps.Count; i++)
        {
            if (jobExecution.StopRequested)
            {
                stopped = true;
                break;
            }

            var stepExecution = await StepExecutionRunner.RunAsync(_steps[i], jobExecution, _repository, cancellationToken).ConfigureAwait(false);
            jobExecution.DeriveExitStatus(stepExecution.ExitStatus);
            _repository.Update(jobExecution);

            if (stepExecution.ExitStatus.IsFailed)
            {
                jobExecution.AddFailureException(stepExecution.ExitStatus.ToString());
                failed = true;
                break;
            }

            if (jobExecution.StopRequested)
            {
                stopped = true;
                break;
            }
        }

        jobExecution.Status = failed ? JobStatus.Failed : JobStatus.Completed;
        if (stopped)
        {
            jobExecution.ExitStatus = jobExecution.ExitStatus.Derive(ExitStatus.Stopped);
        }
        else if (!failed)
        {
            // A successful job is COMPLETED: the RUNNING marker set at launch must not survive the
            // derivation, since RUNNING outranks COMPLETED in the severity order.
            jobExecution.ExitStatus = ExitStatus.Completed.WithDescription(jobExecution.ExitStatus.Description);
        }

        jobExecution.EndTime = DateTimeOffset.UtcNow;
        jobExecution.LastUpdated = jobExecution.EndTime;
        jobExecution.Active = false;
        _repository.Update(jobExecution);

        BilrostInstruments.RecordJob(jobExecution);
        BilrostInstruments.Stop(activity);

        if (_listener is not null)
        {
            await _listener.AfterJobAsync(jobExecution, cancellationToken).ConfigureAwait(false);
        }

        return jobExecution;
    }

    /// <summary>Adapts an <see cref="IFlow"/> to an <see cref="IStep"/> so flows run inside a job.</summary>
    public static IStep AsStep(IFlow flow, IJobRepository repository)
    {
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(repository);
        return new FlowAsStep(flow, repository);
    }
}

/// <summary>
/// Runs an <see cref="IFlow"/> as one step of a job: the flow's internal steps get their
/// own step executions through the repository; the outer step mirrors the job exit status
/// produced by the flow.
/// </summary>
internal sealed class FlowAsStep : IStep
{
    private readonly IFlow _flow;
    private readonly IJobRepository _repository;

    internal FlowAsStep(IFlow flow, IJobRepository repository)
    {
        _flow = flow;
        _repository = repository;
    }

    public string Name => _flow.Id;

    public async ValueTask<StepExecution> StartAsync(StepExecution stepExecution, CancellationToken cancellationToken)
    {
        var jobExecution = stepExecution.JobExecution;
        if (_flow is IFlowRepositoryOwner owner)
        {
            owner.Attach(_repository);
        }

        await _flow.StartAsync(jobExecution, cancellationToken).ConfigureAwait(false);

        stepExecution.Status = jobExecution.IsFailed ? StepStatus.Failed : StepStatus.Completed;
        stepExecution.ExitStatus = jobExecution.ExitStatus;
        stepExecution.EndTime = DateTimeOffset.UtcNow;
        stepExecution.LastUpdated = stepExecution.EndTime;
        _repository.Update(stepExecution);
        return stepExecution;
    }
}

/// <summary>Flows built by <see cref="FlowBuilder"/> receive the job repository when they are
/// attached to a job step; external <see cref="IFlow"/> implementations need nothing.</summary>
internal interface IFlowRepositoryOwner
{
    void Attach(IJobRepository repository);
}