using Bifrost.Engine;

namespace Bifrost;

/// <summary>
/// Fluent entry point: <c>Batch.Step&lt;TIn,TOut&gt;("name")</c>,
/// <c>Batch.Job("name")</c> and <c>Batch.Flow("id")</c>.
/// </summary>
public static class Batch
{
    /// <summary>Starts a chunk step builder.</summary>
    public static StepBuilder<TIn, TOut> Step<TIn, TOut>(string name)
    {
        return new StepBuilder<TIn, TOut>(name);
    }

    /// <summary>Starts a job builder.</summary>
    public static JobBuilder Job(string name)
    {
        return new JobBuilder(name);
    }

    /// <summary>Starts a flow builder.</summary>
    public static FlowBuilder Flow(string id)
    {
        return new FlowBuilder(id);
    }
}

/// <summary>
/// Builds a chunk step: reader, processor, writer, chunk size, listeners, retry
/// (per-exception, max attempts) and skip (per-exception, limit). <c>Build</c> produces
/// a <see cref="ChunkStep{TIn, TOut}"/> ready to run against a repository.
/// </summary>
public sealed class StepBuilder<TIn, TOut>
{
    private IItemReader<TIn>? _reader;
    private IItemProcessor<TIn, TOut>? _processor;
    private IItemWriter<TOut>? _writer;
    private readonly StepExecutionListenerAggregator _listeners = new();
    private IRetryPolicy? _retryPolicy;
    private ISkipPolicy? _skipPolicy;
    private int _chunkSize = 100;

    /// <summary>Creates a step builder.</summary>
    public StepBuilder(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        Name = name;
    }

    /// <summary>The step name.</summary>
    public string Name { get; }

    /// <summary>Sets the chunk size (items written per commit).</summary>
    public StepBuilder<TIn, TOut> Chunk(int chunkSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(chunkSize);
        _chunkSize = chunkSize;
        return this;
    }

    /// <summary>Sets the item reader.</summary>
    public StepBuilder<TIn, TOut> Reader(IItemReader<TIn> reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        _reader = reader;
        return this;
    }

    /// <summary>Sets the item processor.</summary>
    public StepBuilder<TIn, TOut> Processor(IItemProcessor<TIn, TOut> processor)
    {
        ArgumentNullException.ThrowIfNull(processor);
        _processor = processor;
        return this;
    }

    /// <summary>Sets the item writer.</summary>
    public StepBuilder<TIn, TOut> Writer(IItemWriter<TOut> writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        _writer = writer;
        return this;
    }

    /// <summary>Adds a step execution listener (Before/AfterStep).</summary>
    public StepBuilder<TIn, TOut> Listener(IStepExecutionListener listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        _listeners.Add(listener);
        return this;
    }

    /// <summary>Adds a chunk listener (Before/AfterChunk, AfterChunkError).</summary>
    public StepBuilder<TIn, TOut> ChunkListener(IChunkListener listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        _listeners.AddChunkListener(listener);
        return this;
    }

    /// <summary>Adds a read item listener.</summary>
    public StepBuilder<TIn, TOut> ItemReadListener<T>(IItemReadListener<T> listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        _listeners.AddItemReadListener(listener);
        return this;
    }

    /// <summary>Adds a process item listener.</summary>
    public StepBuilder<TIn, TOut> ItemProcessListener<TIn2, TOut2>(IItemProcessListener<TIn2, TOut2> listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        _listeners.AddItemProcessListener(listener);
        return this;
    }

    /// <summary>Adds a write item listener.</summary>
    public StepBuilder<TIn, TOut> ItemWriteListener<T>(IItemWriteListener<T> listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        _listeners.AddItemWriteListener(listener);
        return this;
    }

    /// <summary>Adds a skip listener.</summary>
    public StepBuilder<TIn, TOut> SkipListener<TIn2, TOut2>(ISkipListener<TIn2, TOut2> listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        _listeners.AddSkipListener(listener);
        return this;
    }

    /// <summary>Adds a retry listener.</summary>
    public StepBuilder<TIn, TOut> RetryListener(IRetryListener listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        _listeners.AddRetryListener(listener);
        return this;
    }

    /// <summary>Retries <typeparamref name="TException"/> up to <paramref name="maxAttempts"/>
    /// times per item; other exceptions fail the step.</summary>
    public StepBuilder<TIn, TOut> Retry<TException>(int maxAttempts) where TException : Exception
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxAttempts);
        _retryPolicy = new SimpleRetryPolicy(maxAttempts, new ExceptionClassifierFilter(
            new ExceptionClassifier().Accept<TException>()));
        return this;
    }

    /// <summary>Skips <typeparamref name="TException"/> up to <paramref name="limit"/> times
    /// per step; other exceptions, or one more occurrence, fail the step.</summary>
    public StepBuilder<TIn, TOut> Skip<TException>(int limit) where TException : Exception
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        _skipPolicy = new CompositeSkipPolicy(limit, new ExceptionClassifier().Accept<TException>());
        return this;
    }

    /// <summary>Builds the step; reader, processor and writer are required.</summary>
    public IStep Build(IJobRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        if (_reader is null)
        {
            throw new InvalidOperationException($"Step '{Name}' requires a reader.");
        }

        if (_processor is null)
        {
            throw new InvalidOperationException($"Step '{Name}' requires a processor.");
        }

        if (_writer is null)
        {
            throw new InvalidOperationException($"Step '{Name}' requires a writer.");
        }

        return new ChunkStep<TIn, TOut>(
            Name,
            _reader,
            _processor,
            _writer,
            repository,
            _chunkSize,
            _listeners,
            _retryPolicy,
            _skipPolicy);
    }
}

/// <summary>
/// Builds a job: steps and flows in order, an optional run incrementer, an optional job
/// execution listener, and the restartable flag. <c>Build</c> produces a
/// <see cref="JobRunner"/>; flows are adapted into steps bound to the repository.
/// </summary>
public sealed class JobBuilder
{
    private readonly List<object> _entries = new();
    private IJobParametersIncrementer? _incrementer;
    private IJobExecutionListener? _listener;
    private bool _restartable = true;

    /// <summary>Creates a job builder.</summary>
    public JobBuilder(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        Name = name;
    }

    /// <summary>The job name.</summary>
    public string Name { get; }

    /// <summary>Appends steps to the job, in order.</summary>
    public JobBuilder Steps(params IStep[] steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        for (int i = 0; i < steps.Length; i++)
        {
            ArgumentNullException.ThrowIfNull(steps[i]);
            _entries.Add(steps[i]);
        }

        return this;
    }

    /// <summary>Appends a flow to the job; it runs as a single step.</summary>
    public JobBuilder Flow(IFlow flow)
    {
        ArgumentNullException.ThrowIfNull(flow);
        _entries.Add(flow);
        return this;
    }

    /// <summary>Sets the run incrementer applied on parameter-less launches.</summary>
    public JobBuilder Incrementer(IJobParametersIncrementer incrementer)
    {
        ArgumentNullException.ThrowIfNull(incrementer);
        _incrementer = incrementer;
        return this;
    }

    /// <summary>Sets the job execution listener (Before/AfterJob).</summary>
    public JobBuilder Listener(IJobExecutionListener listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        _listener = listener;
        return this;
    }

    /// <summary>Whether the job can be restarted (default true).</summary>
    public JobBuilder Restartable(bool restartable)
    {
        _restartable = restartable;
        return this;
    }

    /// <summary>Builds the job against a repository.</summary>
    public IJob Build(IJobRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        var steps = new List<IStep>(_entries.Count);
        for (int i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            if (entry is IStep step)
            {
                steps.Add(step);
            }
            else if (entry is IFlow flow)
            {
                steps.Add(JobRunner.AsStep(flow, repository));
            }
        }

        return new JobRunner(Name, steps, repository, _incrementer, _listener, _restartable);
    }
}