namespace Bilrost;

/// <summary>Context handed to chunk listeners.</summary>
public interface IChunkContext
{
    StepExecution StepExecution { get; }
    ExecutionContext ExecutionContext { get; }
}

/// <summary>Job-level callbacks. Registered on a job via the builder.</summary>
public interface IJobExecutionListener
{
    ValueTask BeforeJobAsync(JobExecution execution, CancellationToken cancellationToken);
    ValueTask AfterJobAsync(JobExecution execution, CancellationToken cancellationToken);
}

/// <summary>Step-level callbacks. Return value is ignored; set <c>execution.ExitStatus</c> to influence the step.</summary>
public interface IStepExecutionListener
{
    ValueTask BeforeStepAsync(StepExecution execution, CancellationToken cancellationToken);
    ValueTask AfterStepAsync(StepExecution execution, CancellationToken cancellationToken);
}

/// <summary>Chunk-level callbacks, including the error hook used by retry/skip.</summary>
public interface IChunkListener
{
    ValueTask BeforeChunkAsync(IChunkContext context, CancellationToken cancellationToken);
    ValueTask AfterChunkAsync(IChunkContext context, CancellationToken cancellationToken);
    ValueTask AfterChunkErrorAsync(IChunkContext context, Exception exception, CancellationToken cancellationToken);
}

/// <summary>Read callbacks: before, after (item may be null on end-of-input), and on error.</summary>
public interface IItemReadListener<T>
{
    ValueTask BeforeReadAsync(StepExecution execution, CancellationToken cancellationToken);
    ValueTask AfterReadAsync(StepExecution execution, T? item, CancellationToken cancellationToken);
    ValueTask OnReadErrorAsync(StepExecution execution, Exception exception, CancellationToken cancellationToken);
}

/// <summary>Process callbacks, including the skip hook (called once per skipped item).</summary>
public interface IItemProcessListener<TIn, TOut>
{
    ValueTask BeforeProcessAsync(StepExecution execution, TIn item, CancellationToken cancellationToken);
    ValueTask AfterProcessAsync(StepExecution execution, TIn item, TOut? result, CancellationToken cancellationToken);
    ValueTask OnProcessErrorAsync(StepExecution execution, TIn item, Exception exception, CancellationToken cancellationToken);
}

/// <summary>Write callbacks, including the skip hook (called once per skipped chunk).</summary>
public interface IItemWriteListener<T>
{
    ValueTask BeforeWriteAsync(StepExecution execution, ReadOnlyMemory<T> items, CancellationToken cancellationToken);
    ValueTask AfterWriteAsync(StepExecution execution, ReadOnlyMemory<T> items, CancellationToken cancellationToken);
    ValueTask OnWriteErrorAsync(StepExecution execution, ReadOnlyMemory<T> items, Exception exception, CancellationToken cancellationToken);
}

/// <summary>Base for retry/skip listeners.</summary>
public interface IRetryListener
{
    ValueTask OpenAsync(RetryContext context, CancellationToken cancellationToken);
    ValueTask CloseAsync(RetryContext context, CancellationToken cancellationToken);
}

/// <summary>Called when an item/chunk is skipped, before and after the skip takes effect.</summary>
public interface ISkipListener<TIn, TOut>
{
    ValueTask SkipAsync(StepExecution execution, TIn item, Exception exception, CancellationToken cancellationToken);
}