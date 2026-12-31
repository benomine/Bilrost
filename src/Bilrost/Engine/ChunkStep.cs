namespace Bilrost.Engine;

/// <summary>
/// Chunk-oriented step: reads items one by one into a pooled <see cref="Chunk{T}"/> rented
/// once for the whole step, writes each full chunk through the writer, then commits
/// (<see cref="IJobRepository.Update(StepExecution)"/> + commit count). Supports per-item retry
/// (<see cref="IRetryPolicy"/>), per-item/per-chunk skip (<see cref="ISkipPolicy"/>), the full
/// listener set, and cooperative stop through <see cref="JobExecution.StopRequested"/>.
/// </summary>
public sealed class ChunkStep<TIn, TOut> : IStep
{
    private readonly IItemReader<TIn> _reader;
    private readonly IItemProcessor<TIn, TOut> _processor;
    private readonly IItemWriter<TOut> _writer;
    private readonly IJobRepository _repository;
    private readonly int _chunkSize;
    private readonly StepExecutionListenerAggregator? _listeners;
    private readonly IRetryPolicy? _retryPolicy;
    private readonly ISkipPolicy? _skipPolicy;
    private readonly IChunkListener? _chunkListener;

    /// <summary>True when <c>TIn</c> is a value type. A value-type reader cannot return null, so it
    /// signals end-of-input with <c>default(TIn)</c>; the read loop treats that as end-of-stream.</summary>
    private static readonly bool InIsValueType = typeof(TIn).IsValueType;

    /// <summary>Creates a chunk step.</summary>
    public ChunkStep(
        string name,
        IItemReader<TIn> reader,
        IItemProcessor<TIn, TOut> processor,
        IItemWriter<TOut> writer,
        IJobRepository repository,
        int chunkSize = 100,
        StepExecutionListenerAggregator? listeners = null,
        IRetryPolicy? retryPolicy = null,
        ISkipPolicy? skipPolicy = null,
        IChunkListener? chunkListener = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(chunkSize);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(processor);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(repository);
        _reader = reader;
        _processor = processor;
        _writer = writer;
        _repository = repository;
        _chunkSize = chunkSize;
        _listeners = listeners;
        _retryPolicy = retryPolicy;
        _skipPolicy = skipPolicy;
        _chunkListener = chunkListener;
        Name = name;
    }

    /// <summary>The step name; also the step configuration key used for restart checks.</summary>
    public string Name { get; }

    /// <summary>Runs the chunk loop, mutating and returning <paramref name="stepExecution"/>.</summary>
    public async ValueTask<StepExecution> StartAsync(StepExecution stepExecution, CancellationToken cancellationToken)
    {
        var jobExecution = stepExecution.JobExecution;
        var agg = _listeners;
        var chunk = new Chunk<TOut>(_chunkSize);
        var chunkContext = new ChunkContext(stepExecution);
        try
        {
            var stepListeners = agg?.StepListeners;
            if (stepListeners is not null)
            {
                for (int i = 0; i < stepListeners.Count; i++)
                {
                    await stepListeners[i].BeforeStepAsync(stepExecution, cancellationToken).ConfigureAwait(false);
                }
            }

            stepExecution.SetRunning();
            stepExecution.StartTime = DateTimeOffset.UtcNow;
            stepExecution.LastUpdated = stepExecution.StartTime;
            _repository.Update(stepExecution);

            var skip = new SkipContext(stepExecution.ExecutionContext);
            var readRetry = await OpenRetryAsync(stepExecution, cancellationToken).ConfigureAwait(false);
            var processRetry = await OpenRetryAsync(stepExecution, cancellationToken).ConfigureAwait(false);
            var writeRetry = await OpenRetryAsync(stepExecution, cancellationToken).ConfigureAwait(false);

            var endOfInput = false;
            var stopped = false;
            var failed = false;

            while (true)
            {
                if (jobExecution.StopRequested)
                {
                    stopped = true;
                    break;
                }

                chunk.Clear();
                var chunkActivity = BilrostInstruments.StartChunk(stepExecution, _chunkSize);
                await BeforeChunkAsync(chunkContext, cancellationToken).ConfigureAwait(false);

                var aborted = false;
                while (!chunk.IsFull && !endOfInput)
                {
                    if (jobExecution.StopRequested)
                    {
                        stopped = true;
                        aborted = true;
                        break;
                    }

                    var read = await ReadItemAsync(stepExecution, skip, readRetry, cancellationToken).ConfigureAwait(false);
                    if (read.Kind == PhaseKind.Skip)
                    {
                        continue;
                    }

                    if (read.Kind == PhaseKind.End)
                    {
                        endOfInput = true;
                        break;
                    }

                    if (read.Kind == PhaseKind.Failed)
                    {
                        failed = true;
                        aborted = true;
                        break;
                    }

                    var process = await ProcessItemAsync(read.Item, stepExecution, chunk, skip, processRetry, cancellationToken).ConfigureAwait(false);
                    if (process.Kind == PhaseKind.Skip)
                    {
                        continue;
                    }

                    if (process.Kind == PhaseKind.Failed)
                    {
                        failed = true;
                        aborted = true;
                        break;
                    }

                    if (process.Filtered)
                    {
                        stepExecution.IncrementFilterCount();
                        continue;
                    }

                    chunk.Add(process.Result!);
                }

                if (aborted)
                {
                    BilrostInstruments.Stop(chunkActivity);
                    break;
                }

                if (!chunk.IsEmpty)
                {
                    var outcome = await WriteAndCommitAsync(stepExecution, chunk, skip, writeRetry, chunkContext, cancellationToken).ConfigureAwait(false);
                    chunkActivity?.SetTag("bilrost.chunk.items", chunk.Count);
                    if (outcome == PhaseKind.Failed)
                    {
                        BilrostInstruments.Stop(chunkActivity);
                        failed = true;
                        break;
                    }
                }
                else
                {
                    chunkActivity?.SetTag("bilrost.chunk.items", chunk.Count);
                }

                if (endOfInput)
                {
                    BilrostInstruments.Stop(chunkActivity);
                    break;
                }

                BilrostInstruments.Stop(chunkActivity);
            }

            if (stopped)
            {
                // The contract StepStatus enum has no Stopped member; the stop signal is
                // carried by the exit status (Spring expresses STOPPED through ExitStatus).
                stepExecution.Status = StepStatus.Skipped;
                stepExecution.ExitStatus = ExitStatus.Stopped;
            }
            else if (failed)
            {
                if (!stepExecution.ExitStatus.IsFailed)
                {
                    stepExecution.ExitStatus = ExitStatus.Failed;
                }

                stepExecution.Status = StepStatus.Failed;
            }
            else
            {
                stepExecution.Status = StepStatus.Completed;
                stepExecution.ExitStatus = ExitStatus.Completed;
            }

            if (stepListeners is not null)
            {
                for (int i = 0; i < stepListeners.Count; i++)
                {
                    await stepListeners[i].AfterStepAsync(stepExecution, cancellationToken).ConfigureAwait(false);
                }
            }

            await CloseRetryAsync(readRetry, cancellationToken).ConfigureAwait(false);
            await CloseRetryAsync(processRetry, cancellationToken).ConfigureAwait(false);
            await CloseRetryAsync(writeRetry, cancellationToken).ConfigureAwait(false);

            stepExecution.EndTime = DateTimeOffset.UtcNow;
            stepExecution.LastUpdated = stepExecution.EndTime;
            _repository.Update(stepExecution);
            return stepExecution;
        }
        finally
        {
            chunk.Dispose();
        }
    }

    private enum PhaseKind
    {
        Ok,
        Skip,
        End,
        Failed,
    }

    private async ValueTask<(PhaseKind Kind, TIn? Item)> ReadItemAsync(
        StepExecution stepExecution, SkipContext skip, RetryContext retry, CancellationToken cancellationToken)
    {
        var agg = _listeners;
        while (true)
        {
            var readListeners = agg?.ItemReadListeners;
            if (readListeners is not null)
            {
                for (int i = 0; i < readListeners.Count; i++)
                {
                    if (readListeners[i] is IItemReadListener<TIn> listener)
                    {
                        await listener.BeforeReadAsync(stepExecution, cancellationToken).ConfigureAwait(false);
                    }
                }
            }

            try
            {
                var item = await _reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                if (readListeners is not null)
                {
                    for (int i = 0; i < readListeners.Count; i++)
                    {
                        if (readListeners[i] is IItemReadListener<TIn> listener)
                        {
                            await listener.AfterReadAsync(stepExecution, item, cancellationToken).ConfigureAwait(false);
                        }
                    }
                }

                retry.Count = 0;
                if (item is null || (InIsValueType && EqualityComparer<TIn>.Default.Equals(item, default(TIn))))
                {
                    // End of data: the null read is not an item, so ReadCount stays on the
                    // number of items read, matching Spring Batch semantics.
                    return (PhaseKind.End, default);
                }

                stepExecution.IncrementReadCount();
                return (PhaseKind.Ok, item);
            }
            catch (Exception ex)
            {
                if (readListeners is not null)
                {
                    for (int i = 0; i < readListeners.Count; i++)
                    {
                        if (readListeners[i] is IItemReadListener<TIn> listener)
                        {
                            await listener.OnReadErrorAsync(stepExecution, ex, cancellationToken).ConfigureAwait(false);
                        }
                    }
                }

                if (TrySkip(skip, ex))
                {
                    // Read skip: no item exists, so the skip listener is not invoked (Spring semantics).
                    stepExecution.IncrementReadSkipCount();
                    return (PhaseKind.Skip, default);
                }

                if (TryRetry(retry, ex))
                {
                    continue;
                }

                MarkFailed(stepExecution, ex);
                return (PhaseKind.Failed, default);
            }
        }
    }

    private async ValueTask<(PhaseKind Kind, bool Filtered, TOut? Result)> ProcessItemAsync(
        TIn? item, StepExecution stepExecution, Chunk<TOut> chunk, SkipContext skip, RetryContext retry, CancellationToken cancellationToken)
    {
        var agg = _listeners;
        while (true)
        {
            var processListeners = agg?.ItemProcessListeners;
            if (processListeners is not null)
            {
                for (int i = 0; i < processListeners.Count; i++)
                {
                    if (processListeners[i] is IItemProcessListener<TIn, TOut> listener)
                    {
                        await listener.BeforeProcessAsync(stepExecution, item!, cancellationToken).ConfigureAwait(false);
                    }
                }
            }

            try
            {
                var result = await _processor.ProcessAsync(item!, cancellationToken).ConfigureAwait(false);
                if (processListeners is not null)
                {
                    for (int i = 0; i < processListeners.Count; i++)
                    {
                        if (processListeners[i] is IItemProcessListener<TIn, TOut> listener)
                        {
                            await listener.AfterProcessAsync(stepExecution, item!, result, cancellationToken).ConfigureAwait(false);
                        }
                    }
                }

                retry.Count = 0;
                if (result is null)
                {
                    return (PhaseKind.Ok, true, default);
                }

                return (PhaseKind.Ok, false, result);
            }
            catch (Exception ex)
            {
                if (processListeners is not null)
                {
                    for (int i = 0; i < processListeners.Count; i++)
                    {
                        if (processListeners[i] is IItemProcessListener<TIn, TOut> listener)
                        {
                            await listener.OnProcessErrorAsync(stepExecution, item!, ex, cancellationToken).ConfigureAwait(false);
                        }
                    }
                }

                if (TrySkip(skip, ex))
                {
                    stepExecution.IncrementProcessSkipCount();
                    var skipListeners = agg?.ItemSkipListeners;
                    if (skipListeners is not null)
                    {
                        for (int i = 0; i < skipListeners.Count; i++)
                        {
                            if (skipListeners[i] is ISkipListener<TIn, TOut> skipListener)
                            {
                                await skipListener.SkipAsync(stepExecution, item!, ex, cancellationToken).ConfigureAwait(false);
                            }
                        }
                    }

                    return (PhaseKind.Skip, false, default);
                }

                if (TryRetry(retry, ex))
                {
                    continue;
                }

                MarkFailed(stepExecution, ex);
                return (PhaseKind.Failed, false, default);
            }
        }
    }

    private async ValueTask<PhaseKind> WriteAndCommitAsync(
        StepExecution stepExecution, Chunk<TOut> chunk, SkipContext skip, RetryContext retry, ChunkContext chunkContext, CancellationToken cancellationToken)
    {
        var agg = _listeners;
        var items = chunk.ItemsMemory;
        var writeListeners = agg?.ItemWriteListeners;
        if (writeListeners is not null)
        {
            for (int i = 0; i < writeListeners.Count; i++)
            {
                if (writeListeners[i] is IItemWriteListener<TOut> listener)
                {
                    await listener.BeforeWriteAsync(stepExecution, items, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        var success = false;
        while (true)
        {
            try
            {
                await _writer.WriteAsync(items, cancellationToken).ConfigureAwait(false);
                success = true;
                break;
            }
            catch (Exception ex)
            {
                if (writeListeners is not null)
                {
                    for (int i = 0; i < writeListeners.Count; i++)
                    {
                        if (writeListeners[i] is IItemWriteListener<TOut> listener)
                        {
                            await listener.OnWriteErrorAsync(stepExecution, items, ex, cancellationToken).ConfigureAwait(false);
                        }
                    }
                }

                await AfterChunkErrorAsync(chunkContext, ex, cancellationToken).ConfigureAwait(false);
                stepExecution.IncrementRollbackCount();

                if (TrySkip(skip, ex))
                {
                    // A write failure skips the whole chunk. The skip listener takes the
                    // input item (TIn), which the write phase no longer holds, so it is
                    // not invoked here; the chunk is counted as skipped and committed.
                    stepExecution.IncrementWriteSkipCount();
                    break;
                }

                if (TryRetry(retry, ex))
                {
                    continue;
                }

                MarkFailed(stepExecution, ex);
                return PhaseKind.Failed;
            }
        }

        if (success)
        {
            if (writeListeners is not null)
            {
                for (int i = 0; i < writeListeners.Count; i++)
                {
                    if (writeListeners[i] is IItemWriteListener<TOut> listener)
                    {
                        await listener.AfterWriteAsync(stepExecution, items, cancellationToken).ConfigureAwait(false);
                    }
                }
            }

            stepExecution.IncrementWriteCount(chunk.Count);
        }

        // Commit: persist counters + context snapshot, then count the commit.
        stepExecution.IncrementCommitCount();
        stepExecution.LastUpdated = DateTimeOffset.UtcNow;
        _repository.Update(stepExecution);
        BilrostInstruments.RecordChunkCommit(stepExecution, chunk.Count);
        await AfterChunkAsync(chunkContext, cancellationToken).ConfigureAwait(false);
        retry.Count = 0;
        return success ? PhaseKind.Ok : PhaseKind.Skip;
    }

    private bool TrySkip(SkipContext context, Exception exception)
    {
        if (_skipPolicy is null)
        {
            return false;
        }

        context.Exception = exception;
        context.Executions++;
        if (_skipPolicy.Decide(context))
        {
            context.Skips++;
            return true;
        }

        context.Fatal = true;
        return false;
    }

    private bool TryRetry(RetryContext context, Exception exception)
    {
        if (_retryPolicy is null)
        {
            return false;
        }

        context.Exception = exception;
        context.Count++;
        if (_retryPolicy.CanRetry(context))
        {
            return true;
        }

        context.Dead = true;
        return false;
    }

    private static void MarkFailed(StepExecution execution, Exception exception)
    {
        execution.ExitStatus = ExitStatus.Failed.WithDescription(exception.GetType().Name + ": " + exception.Message);
    }

    private async ValueTask<RetryContext> OpenRetryAsync(StepExecution execution, CancellationToken cancellationToken)
    {
        var context = new RetryContext(execution.ExecutionContext);
        _retryPolicy?.Open();
        var retryListeners = _listeners?.RetryListeners;
        if (retryListeners is not null)
        {
            for (int i = 0; i < retryListeners.Count; i++)
            {
                await retryListeners[i].OpenAsync(context, cancellationToken).ConfigureAwait(false);
            }
        }

        return context;
    }

    private async ValueTask CloseRetryAsync(RetryContext context, CancellationToken cancellationToken)
    {
        _retryPolicy?.Close(context);
        var retryListeners = _listeners?.RetryListeners;
        if (retryListeners is not null)
        {
            for (int i = 0; i < retryListeners.Count; i++)
            {
                await retryListeners[i].CloseAsync(context, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async ValueTask BeforeChunkAsync(ChunkContext context, CancellationToken cancellationToken)
    {
        if (_chunkListener is not null)
        {
            await _chunkListener.BeforeChunkAsync(context, cancellationToken).ConfigureAwait(false);
        }

        var chunkListeners = _listeners?.ChunkListeners;
        if (chunkListeners is not null)
        {
            for (int i = 0; i < chunkListeners.Count; i++)
            {
                await chunkListeners[i].BeforeChunkAsync(context, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async ValueTask AfterChunkAsync(ChunkContext context, CancellationToken cancellationToken)
    {
        if (_chunkListener is not null)
        {
            await _chunkListener.AfterChunkAsync(context, cancellationToken).ConfigureAwait(false);
        }

        var chunkListeners = _listeners?.ChunkListeners;
        if (chunkListeners is not null)
        {
            for (int i = 0; i < chunkListeners.Count; i++)
            {
                await chunkListeners[i].AfterChunkAsync(context, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async ValueTask AfterChunkErrorAsync(ChunkContext context, Exception exception, CancellationToken cancellationToken)
    {
        if (_chunkListener is not null)
        {
            await _chunkListener.AfterChunkErrorAsync(context, exception, cancellationToken).ConfigureAwait(false);
        }

        var chunkListeners = _listeners?.ChunkListeners;
        if (chunkListeners is not null)
        {
            for (int i = 0; i < chunkListeners.Count; i++)
            {
                await chunkListeners[i].AfterChunkErrorAsync(context, exception, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}