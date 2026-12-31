namespace Bifrost;

/// <summary>
/// Reads one item at a time. Returning <c>null</c> signals end-of-input (Spring's
/// <c>ItemReader.read() == null</c>). Implementations must be resumable through the
/// step <see cref="ExecutionContext"/> (cursor, line number, keyset watermark...).
/// </summary>
public interface IItemReader<T>
{
    ValueTask<T?> ReadAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Transforms one item. Returning <c>null</c> filters the item out of the chunk
/// (counted as a filter, not a write), mirroring Spring's processor semantics.
/// </summary>
public interface IItemProcessor<TIn, TOut>
{
    ValueTask<TOut?> ProcessAsync(TIn item, CancellationToken cancellationToken);
}

/// <summary>
/// Writes one committed chunk. Implementations receive the chunk as
/// <see cref="ReadOnlyMemory{T}"/> and should slice to <see cref="Span{T}"/>
/// via <c>items.Span</c> — no copying, no per-chunk list allocation.
/// </summary>
public interface IItemWriter<T>
{
    ValueTask WriteAsync(ReadOnlyMemory<T> items, CancellationToken cancellationToken);
}

/// <summary>Reader backed by a callback. Zero allocation beyond the delegate itself.</summary>
public sealed class ItemReaderDelegate<T> : IItemReader<T>
{
    private readonly Func<CancellationToken, ValueTask<T?>> _read;

    public ItemReaderDelegate(Func<CancellationToken, ValueTask<T?>> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        _read = read;
    }

    public ValueTask<T?> ReadAsync(CancellationToken cancellationToken) => _read(cancellationToken);
}

/// <summary>Processor backed by a callback.</summary>
public sealed class ItemProcessorDelegate<TIn, TOut> : IItemProcessor<TIn, TOut>
{
    private readonly Func<TIn, CancellationToken, ValueTask<TOut?>> _process;

    public ItemProcessorDelegate(Func<TIn, CancellationToken, ValueTask<TOut?>> process)
    {
        ArgumentNullException.ThrowIfNull(process);
        _process = process;
    }

    public ValueTask<TOut?> ProcessAsync(TIn item, CancellationToken cancellationToken) => _process(item, cancellationToken);
}

/// <summary>Writer backed by a callback.</summary>
public sealed class ItemWriterDelegate<T> : IItemWriter<T>
{
    private readonly Func<ReadOnlyMemory<T>, CancellationToken, ValueTask> _write;

    public ItemWriterDelegate(Func<ReadOnlyMemory<T>, CancellationToken, ValueTask> write)
    {
        ArgumentNullException.ThrowIfNull(write);
        _write = write;
    }

    public ValueTask WriteAsync(ReadOnlyMemory<T> items, CancellationToken cancellationToken) => _write(items, cancellationToken);
}

/// <summary>
/// Reader over a contiguous memory block. Uses a span cursor, so reading is
/// allocation-free: items are handed out by slicing, not by copying.
/// </summary>
public sealed class MemoryItemReader<T> : IItemReader<T>
{
    private readonly ReadOnlyMemory<T> _items;
    private int _position;

    public MemoryItemReader(ReadOnlyMemory<T> items)
    {
        _items = items;
        _position = 0;
    }

    public int Count => _items.Length;
    public int Position => _position;
    public bool IsComplete => _position >= _items.Length;

    public ValueTask<T?> ReadAsync(CancellationToken cancellationToken)
    {
        if (_position >= _items.Length)
        {
            return new ValueTask<T?>(default(T));
        }

        var item = _items.Span[_position++];
        return new ValueTask<T?>(item);
    }

    /// <summary>Restores the cursor from an execution context (resumability).</summary>
    public void Restore(ExecutionContext context)
    {
        if (context.Contains(CursorKey))
        {
            _position = context.GetAsInt(CursorKey);
        }
    }

    public void Save(ExecutionContext context) => context.Put(CursorKey, _position);

    public const string CursorKey = "batch.reader.cursor";
}

/// <summary>Reader backed by an async stream; the source owns the allocation budget.</summary>
public sealed class AsyncEnumerableItemReader<T> : IItemReader<T>
{
    private IAsyncEnumerator<T>? _enumerator;

    public AsyncEnumerableItemReader(Func<CancellationToken, IAsyncEnumerable<T>> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        Factory = factory;
    }

    private Func<CancellationToken, IAsyncEnumerable<T>> Factory { get; }

    public async ValueTask<T?> ReadAsync(CancellationToken cancellationToken)
    {
        _enumerator ??= (Factory(cancellationToken).GetAsyncEnumerator(cancellationToken));
        if (await _enumerator.MoveNextAsync().ConfigureAwait(false))
        {
            return _enumerator.Current;
        }

        await _enumerator.DisposeAsync().ConfigureAwait(false);
        _enumerator = null;
        return default;
    }
}

/// <summary>Writer that fans a chunk out to several writers in order.</summary>
public sealed class CompositeItemWriter<T> : IItemWriter<T>
{
    private readonly IItemWriter<T>[] _writers;

    public CompositeItemWriter(params IItemWriter<T>[] writers)
    {
        ArgumentNullException.ThrowIfNull(writers);
        if (writers.Length == 0)
        {
            throw new ArgumentException("At least one writer is required.", nameof(writers));
        }

        _writers = writers;
    }

    public async ValueTask WriteAsync(ReadOnlyMemory<T> items, CancellationToken cancellationToken)
    {
        foreach (var writer in _writers)
        {
            await writer.WriteAsync(items, cancellationToken).ConfigureAwait(false);
        }
    }
}

/// <summary>
/// Adapter that adapts a per-item callback to the chunk interface; iterates the
/// chunk as a span to keep the loop allocation-free.
/// </summary>
public sealed class ItemWriterAdapter<T> : IItemWriter<T>
{
    private readonly Action<T> _write;

    public ItemWriterAdapter(Action<T> write)
    {
        ArgumentNullException.ThrowIfNull(write);
        _write = write;
    }

    public ValueTask WriteAsync(ReadOnlyMemory<T> items, CancellationToken cancellationToken)
    {
        var span = items.Span;
        for (int i = 0; i < span.Length; i++)
        {
            _write(span[i]);
        }

        return default;
    }
}