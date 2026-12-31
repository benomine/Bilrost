namespace Bifrost.Engine;

/// <summary>Decides the next flow state from the last step execution.</summary>
public interface IDecider
{
    /// <summary>Returns the exit status whose <c>Code</c> names the state to run next.</summary>
    ExitStatus Decide(StepExecution lastStepExecution, JobExecution jobExecution);
}

/// <summary>
/// Builds a flow of steps with control semantics:
/// <see cref="Next"/> (sequence), <see cref="Split"/> (parallel branches, consecutive
/// Split calls merge into one parallel split, <c>maxSize</c> caps concurrency),
/// <see cref="Decision"/> (state-based routing through an <see cref="IDecider"/>),
/// <see cref="Switch"/> (branch chosen by the last step's exit count, null = default),
/// <see cref="While"/> (loop while a predicate on the job execution holds).
/// </summary>
public sealed class FlowBuilder
{
    private readonly List<FlowDefinition> _definitions = new();
    private readonly Dictionary<string, IStep> _steps = new();
    private readonly List<List<Action<FlowBuilder>>> _pendingBranches = new();
    private int? _pendingMaxSize;

    /// <summary>Creates a flow builder with the given flow id.</summary>
    public FlowBuilder(string id)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        Id = id;
    }

    /// <summary>The flow id, used as the step name when the flow runs inside a job.</summary>
    public string Id { get; }

    /// <summary>Appends a step to the sequence. <paramref name="onCommitted"/> records the
    /// state on which the step runs; on failure the flow stops.</summary>
    public FlowBuilder Next(IStep step, string? onCommitted = null)
    {
        ArgumentNullException.ThrowIfNull(step);
        FlushPending();
        _steps[step.Name] = step;
        _definitions.Add(FlowDefinition.Step(step, onCommitted));
        return this;
    }

    /// <summary>Adds a parallel branch. Consecutive <c>Split</c> calls run in parallel as
    /// one split element; <paramref name="maxSize"/> limits concurrent branches.</summary>
    public FlowBuilder Split(Action<FlowBuilder> branchFactory, int? maxSize = null)
    {
        ArgumentNullException.ThrowIfNull(branchFactory);
        _pendingBranches.Add([branchFactory]);
        if (_pendingBranches.Count > 1)
        {
            // merge consecutive splits into a single parallel group
            _pendingBranches[0].Add(branchFactory);
            _pendingBranches.RemoveAt(_pendingBranches.Count - 1);
        }

        if (maxSize is not null)
        {
            _pendingMaxSize = maxSize;
        }

        return this;
    }

    /// <summary>Routes to a state step chosen by the decider; the matched state step runs
    /// inline and the sequence continues afterwards.</summary>
    public FlowBuilder Decision(IDecider decider, params (string state, IStep step)[] stateSteps)
    {
        ArgumentNullException.ThrowIfNull(decider);
        ArgumentNullException.ThrowIfNull(stateSteps);
        FlushPending();
        for (int i = 0; i < stateSteps.Length; i++)
        {
            _steps[stateSteps[i].step.Name] = stateSteps[i].step;
        }

        _definitions.Add(FlowDefinition.Decision(decider, stateSteps));
        return this;
    }

    /// <summary>Runs the step named <paramref name="onCommitted"/>, then picks the branch
    /// whose count equals the executed step's exit count; a null count is the default branch.</summary>
    public FlowBuilder Switch(string onCommitted, params (int? count, IStep step)[] steps)
    {
        ArgumentException.ThrowIfNullOrEmpty(onCommitted);
        ArgumentNullException.ThrowIfNull(steps);
        FlushPending();
        for (int i = 0; i < steps.Length; i++)
        {
            _steps[steps[i].step.Name] = steps[i].step;
        }

        _definitions.Add(FlowDefinition.Switch(onCommitted, steps));
        return this;
    }

    /// <summary>Loops the given steps while the condition on the job execution holds.</summary>
    public FlowBuilder While(Func<JobExecution, bool> condition, params IStep[] steps)
    {
        ArgumentNullException.ThrowIfNull(condition);
        ArgumentNullException.ThrowIfNull(steps);
        FlushPending();
        for (int i = 0; i < steps.Length; i++)
        {
            _steps[steps[i].Name] = steps[i];
        }

        _definitions.Add(FlowDefinition.While(condition, steps));
        return this;
    }

    /// <summary>Materializes the flow definition into an executable <see cref="IFlow"/>.</summary>
    public IFlow Build()
    {
        return new FlowExecution(Id, BuildElements());
    }

    internal List<FlowElement> BuildElements()
    {
        FlushPending();
        var elements = new List<FlowElement>(_definitions.Count);
        for (int i = 0; i < _definitions.Count; i++)
        {
            elements.Add(_definitions[i].Materialize(_steps));
        }

        return elements;
    }

    private void FlushPending()
    {
        if (_pendingBranches.Count > 0)
        {
            var merged = _pendingBranches[0];
            _pendingBranches.Clear();
            _definitions.Add(FlowDefinition.Split(merged, _pendingMaxSize));
            _pendingMaxSize = null;
        }
    }
}

/// <summary>One control element of a built flow.</summary>
internal abstract class FlowElement
{
    public abstract ValueTask<bool> RunAsync(JobExecution jobExecution, IJobRepository repository, CancellationToken cancellationToken);
}

/// <summary>Sequence element: runs one step, derives the job exit status, stops on failure.</summary>
internal sealed class StepElement(IStep step, string? onCommitted) : FlowElement
{
    public override async ValueTask<bool> RunAsync(JobExecution jobExecution, IJobRepository repository, CancellationToken cancellationToken)
    {
        var stepExecution = await StepExecutionRunner.RunAsync(step, jobExecution, repository, cancellationToken).ConfigureAwait(false);
        jobExecution.DeriveExitStatus(stepExecution.ExitStatus);
        repository.Update(jobExecution);
        if (stepExecution.ExitStatus.IsFailed)
        {
            return false;
        }

        return onCommitted is null || onCommitted == stepExecution.ExitStatus.Code;
    }
}

/// <summary>Parallel element: runs every branch as a task; <c>maxSize</c> gates concurrency
/// with a semaphore. Branch step creation is serialized by the shared runner.</summary>
internal sealed class SplitElement(List<FlowElement[]> branches, int? maxSize) : FlowElement
{
    public override async ValueTask<bool> RunAsync(JobExecution jobExecution, IJobRepository repository, CancellationToken cancellationToken)
    {
        var semaphore = maxSize is null or <= 0 ? null : new SemaphoreSlim(maxSize.Value);
        var tasks = new Task<bool>[branches.Count];
        for (int i = 0; i < branches.Count; i++)
        {
            tasks[i] = RunBranchAsync(branches[i], jobExecution, repository, semaphore, cancellationToken);
        }

        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        semaphore?.Dispose();
        for (int i = 0; i < results.Length; i++)
        {
            if (!results[i])
            {
                return false;
            }
        }

        return true;
    }

    private static async Task<bool> RunBranchAsync(
        FlowElement[] branch, JobExecution jobExecution, IJobRepository repository, SemaphoreSlim? semaphore, CancellationToken cancellationToken)
    {
        if (semaphore is not null)
        {
            await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            for (int i = 0; i < branch.Length; i++)
            {
                if (jobExecution.StopRequested)
                {
                    return true;
                }

                if (!await branch[i].RunAsync(jobExecution, repository, cancellationToken).ConfigureAwait(false))
                {
                    return false;
                }
            }

            return true;
        }
        finally
        {
            semaphore?.Release();
        }
    }
}

/// <summary>Decision element: asks the decider for a state and runs the step registered
/// for that state code; unmatched states continue the sequence.</summary>
internal sealed class DecisionElement(IDecider decider, (string state, IStep step)[] stateSteps) : FlowElement
{
    public override async ValueTask<bool> RunAsync(JobExecution jobExecution, IJobRepository repository, CancellationToken cancellationToken)
    {
        var executions = jobExecution.StepExecutions;
        if (executions.Count == 0)
        {
            return true;
        }

        var last = executions[executions.Count - 1];
        var state = decider.Decide(last, jobExecution);
        jobExecution.DeriveExitStatus(state);
        for (int i = 0; i < stateSteps.Length; i++)
        {
            if (stateSteps[i].state == state.Code)
            {
                var stepExecution = await StepExecutionRunner.RunAsync(stateSteps[i].step, jobExecution, repository, cancellationToken).ConfigureAwait(false);
                jobExecution.DeriveExitStatus(stepExecution.ExitStatus);
                repository.Update(jobExecution);
                return !stepExecution.ExitStatus.IsFailed;
            }
        }

        return true;
    }
}

/// <summary>Switch element: runs the named step, then selects the branch matching its exit
/// count; null count is the default branch.</summary>
internal sealed class SwitchElement(string onCommitted, (int? count, IStep step)[] steps, Dictionary<string, IStep> registry) : FlowElement
{
    public override async ValueTask<bool> RunAsync(JobExecution jobExecution, IJobRepository repository, CancellationToken cancellationToken)
    {
        if (!registry.TryGetValue(onCommitted, out var first))
        {
            return true;
        }

        var executed = await StepExecutionRunner.RunAsync(first, jobExecution, repository, cancellationToken).ConfigureAwait(false);
        jobExecution.DeriveExitStatus(executed.ExitStatus);
        repository.Update(jobExecution);
        if (executed.ExitStatus.IsFailed)
        {
            return false;
        }

        var count = executed.ExitCount;
        IStep? fallback = null;
        for (int i = 0; i < steps.Length; i++)
        {
            if (steps[i].count == count)
            {
                var target = await StepExecutionRunner.RunAsync(steps[i].step, jobExecution, repository, cancellationToken).ConfigureAwait(false);
                jobExecution.DeriveExitStatus(target.ExitStatus);
                repository.Update(jobExecution);
                return !target.ExitStatus.IsFailed;
            }

            if (steps[i].count is null)
            {
                fallback = steps[i].step;
            }
        }

        if (fallback is not null)
        {
            var fb = await StepExecutionRunner.RunAsync(fallback, jobExecution, repository, cancellationToken).ConfigureAwait(false);
            jobExecution.DeriveExitStatus(fb.ExitStatus);
            repository.Update(jobExecution);
            return !fb.ExitStatus.IsFailed;
        }

        return true;
    }
}

/// <summary>While element: loops its steps while the condition holds; stop request exits cleanly.</summary>
internal sealed class WhileElement(Func<JobExecution, bool> condition, IStep[] steps) : FlowElement
{
    public override async ValueTask<bool> RunAsync(JobExecution jobExecution, IJobRepository repository, CancellationToken cancellationToken)
    {
        while (condition(jobExecution))
        {
            if (jobExecution.StopRequested)
            {
                return true;
            }

            for (int i = 0; i < steps.Length; i++)
            {
                var stepExecution = await StepExecutionRunner.RunAsync(steps[i], jobExecution, repository, cancellationToken).ConfigureAwait(false);
                jobExecution.DeriveExitStatus(stepExecution.ExitStatus);
                repository.Update(jobExecution);
                if (stepExecution.ExitStatus.IsFailed)
                {
                    return false;
                }
            }
        }

        return true;
    }
}

/// <summary>The executable flow produced by <see cref="FlowBuilder"/>. It runs as an
/// <see cref="IFlow"/> inside a job step (see <see cref="JobRunner.AsStep"/>); the
/// repository is attached when the flow is attached to the job.</summary>
internal sealed class FlowExecution(string id, List<FlowElement> elements) : IFlow, IFlowRepositoryOwner
{
    private IJobRepository? _repository;

    public string Id => id;

    public void Attach(IJobRepository repository) => _repository = repository;

    public async ValueTask<JobExecution> StartAsync(JobExecution jobExecution, CancellationToken cancellationToken)
    {
        var repository = _repository ?? throw new InvalidOperationException(
            $"Flow '{id}' has no job repository. Run the flow through JobBuilder.Flow(...) so it is attached to the job repository.");
        for (int i = 0; i < elements.Count; i++)
        {
            if (jobExecution.StopRequested)
            {
                break;
            }

            if (!await elements[i].RunAsync(jobExecution, repository, cancellationToken).ConfigureAwait(false))
            {
                break;
            }
        }

        return jobExecution;
    }
}

/// <summary>A captured flow definition entry, materialized at build time.</summary>
internal sealed class FlowDefinition
{
    private readonly int _kind;
    private readonly IStep _step = null!;
    private readonly string? _onCommitted;
    private readonly List<Action<FlowBuilder>> _branchFactories = [];
    private readonly int? _maxSize;
    private readonly IDecider _decider = null!;
    private readonly (string state, IStep step)[] _stateSteps = [];
    private readonly string _onCommittedName = string.Empty;
    private readonly (int? count, IStep step)[] _switchSteps = [];
    private readonly Func<JobExecution, bool> _condition = null!;
    private readonly IStep[] _whileSteps = [];

    private FlowDefinition(int kind)
    {
        _kind = kind;
    }

    private FlowDefinition(int kind, IStep step, string? onCommitted) : this(kind)
    {
        _step = step;
        _onCommitted = onCommitted;
    }

    private FlowDefinition(int kind, List<Action<FlowBuilder>> branchFactories, int? maxSize) : this(kind)
    {
        _branchFactories = branchFactories;
        _maxSize = maxSize;
    }

    private FlowDefinition(int kind, IDecider decider, (string state, IStep step)[] stateSteps) : this(kind)
    {
        _decider = decider;
        _stateSteps = stateSteps;
    }

    private FlowDefinition(int kind, string onCommittedName, (int? count, IStep step)[] switchSteps) : this(kind)
    {
        _onCommittedName = onCommittedName;
        _switchSteps = switchSteps;
    }

    private FlowDefinition(int kind, Func<JobExecution, bool> condition, IStep[] whileSteps) : this(kind)
    {
        _condition = condition;
        _whileSteps = whileSteps;
    }

    public static FlowDefinition Step(IStep step, string? onCommitted)
    {
        return new FlowDefinition(0, step, onCommitted);
    }

    public static FlowDefinition Split(List<Action<FlowBuilder>> branchFactories, int? maxSize)
    {
        return new FlowDefinition(1, branchFactories, maxSize);
    }

    public static FlowDefinition Decision(IDecider decider, (string state, IStep step)[] stateSteps)
    {
        return new FlowDefinition(2, decider, stateSteps);
    }

    public static FlowDefinition Switch(string onCommitted, (int? count, IStep step)[] steps)
    {
        return new FlowDefinition(3, onCommitted, steps);
    }

    public static FlowDefinition While(Func<JobExecution, bool> condition, IStep[] steps)
    {
        return new FlowDefinition(4, condition, steps);
    }

    public FlowElement Materialize(Dictionary<string, IStep> registry)
    {
        switch (_kind)
        {
            case 0:
                return new StepElement(_step, _onCommitted);
            case 1:
                var branches = new List<FlowElement[]>(_branchFactories.Count);
                for (int i = 0; i < _branchFactories.Count; i++)
                {
                    var branchBuilder = new FlowBuilder("branch-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    _branchFactories[i](branchBuilder);
                    branches.Add(branchBuilder.BuildElements().ToArray());
                }

                return new SplitElement(branches, _maxSize);
            case 2:
                return new DecisionElement(_decider, _stateSteps);
            case 3:
                return new SwitchElement(_onCommittedName, _switchSteps, registry);
            default:
                return new WhileElement(_condition, _whileSteps);
        }
    }
}