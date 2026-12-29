namespace Bifrost.Engine;

/// <summary>
/// Composes multiple listeners into one: step, chunk, item read/process/write, retry and skip
/// listeners are all collected here and invoked in registration order by the step engine.
/// Generic item listeners are stored type-erased and matched at call time against the
/// step's <c>TIn</c>/<c>TOut</c>, so no reflection is used.
/// </summary>
public sealed class StepExecutionListenerAggregator : IStepExecutionListener, IChunkListener
{
    private readonly List<IStepExecutionListener> _step = new();
    private readonly List<IChunkListener> _chunk = new();
    private readonly List<object> _read = new();
    private readonly List<object> _process = new();
    private readonly List<object> _write = new();
    private readonly List<object> _skip = new();
    private readonly List<IRetryListener> _retry = new();

    /// <summary>Creates an aggregator pre-seeded with the given step execution listeners.</summary>
    public StepExecutionListenerAggregator(params IStepExecutionListener[] listeners)
    {
        ArgumentNullException.ThrowIfNull(listeners);
        for (int i = 0; i < listeners.Length; i++)
        {
            var listener = listeners[i];
            if (listener is not null)
            {
                _step.Add(listener);
            }
        }
    }

    /// <summary>Registers one step execution listener.</summary>
    public StepExecutionListenerAggregator Add(IStepExecutionListener listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        _step.Add(listener);
        return this;
    }

    /// <summary>Registers one chunk listener.</summary>
    public StepExecutionListenerAggregator AddChunkListener(IChunkListener listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        _chunk.Add(listener);
        return this;
    }

    /// <summary>Registers a read listener; invoked when the step's input type matches <typeparamref name="T"/>.</summary>
    public StepExecutionListenerAggregator AddItemReadListener<T>(IItemReadListener<T> listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        _read.Add(listener);
        return this;
    }

    /// <summary>Registers a process listener; invoked when the step's input/output types match.</summary>
    public StepExecutionListenerAggregator AddItemProcessListener<TIn, TOut>(IItemProcessListener<TIn, TOut> listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        _process.Add(listener);
        return this;
    }

    /// <summary>Registers a write listener; invoked when the step's output type matches <typeparamref name="T"/>.</summary>
    public StepExecutionListenerAggregator AddItemWriteListener<T>(IItemWriteListener<T> listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        _write.Add(listener);
        return this;
    }

    /// <summary>Registers a skip listener; invoked when the step's input/output types match.</summary>
    public StepExecutionListenerAggregator AddSkipListener<TIn, TOut>(ISkipListener<TIn, TOut> listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        _skip.Add(listener);
        return this;
    }

    /// <summary>Registers a retry listener; opened/closed with each retry context.</summary>
    public StepExecutionListenerAggregator AddRetryListener(IRetryListener listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        _retry.Add(listener);
        return this;
    }

    /// <summary>Registered step execution listeners, in registration order.</summary>
    public IReadOnlyList<IStepExecutionListener> StepListeners => _step;

    /// <summary>Registered chunk listeners, in registration order.</summary>
    public IReadOnlyList<IChunkListener> ChunkListeners => _chunk;

    /// <summary>Registered read listeners (type-erased; matched as <c>IItemReadListener&lt;TIn&gt;</c>).</summary>
    public IReadOnlyList<object> ItemReadListeners => _read;

    /// <summary>Registered process listeners (type-erased; matched as <c>IItemProcessListener&lt;TIn,TOut&gt;</c>).</summary>
    public IReadOnlyList<object> ItemProcessListeners => _process;

    /// <summary>Registered write listeners (type-erased; matched as <c>IItemWriteListener&lt;TOut&gt;</c>).</summary>
    public IReadOnlyList<object> ItemWriteListeners => _write;

    /// <summary>Registered skip listeners (type-erased; matched as <c>ISkipListener&lt;TIn,TOut&gt;</c>).</summary>
    public IReadOnlyList<object> ItemSkipListeners => _skip;

    /// <summary>Registered retry listeners, in registration order.</summary>
    public IReadOnlyList<IRetryListener> RetryListeners => _retry;

    /// <summary>Invokes <c>BeforeStepAsync</c> on all registered step listeners.</summary>
    public async ValueTask BeforeStepAsync(StepExecution execution, CancellationToken cancellationToken)
    {
        for (int i = 0; i < _step.Count; i++)
        {
            await _step[i].BeforeStepAsync(execution, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Invokes <c>AfterStepAsync</c> on all registered step listeners.</summary>
    public async ValueTask AfterStepAsync(StepExecution execution, CancellationToken cancellationToken)
    {
        for (int i = 0; i < _step.Count; i++)
        {
            await _step[i].AfterStepAsync(execution, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Invokes <c>BeforeChunkAsync</c> on all registered chunk listeners.</summary>
    public async ValueTask BeforeChunkAsync(IChunkContext context, CancellationToken cancellationToken)
    {
        for (int i = 0; i < _chunk.Count; i++)
        {
            await _chunk[i].BeforeChunkAsync(context, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Invokes <c>AfterChunkAsync</c> on all registered chunk listeners.</summary>
    public async ValueTask AfterChunkAsync(IChunkContext context, CancellationToken cancellationToken)
    {
        for (int i = 0; i < _chunk.Count; i++)
        {
            await _chunk[i].AfterChunkAsync(context, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Invokes <c>AfterChunkErrorAsync</c> on all registered chunk listeners.</summary>
    public async ValueTask AfterChunkErrorAsync(IChunkContext context, Exception exception, CancellationToken cancellationToken)
    {
        for (int i = 0; i < _chunk.Count; i++)
        {
            await _chunk[i].AfterChunkErrorAsync(context, exception, cancellationToken).ConfigureAwait(false);
        }
    }
}