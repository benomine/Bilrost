namespace Bifrost;

/// <summary>
/// Reusable chunk buffer. The buffer is rented from <see cref="System.Buffers.ArrayPool{T}"/> and
/// returned on <see cref="Dispose"/>, so a step runs with a single per-chunk-size
/// allocation for its whole life. All access is span-based.
/// </summary>
public sealed class Chunk<T> : IDisposable
{
    private T[]? _array;
    private int _count;

    public Chunk(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        ArgumentOutOfRangeException.ThrowIfZero(capacity);
        Capacity = capacity;
        _array = System.Buffers.ArrayPool<T>.Shared.Rent(capacity);
        _count = 0;
    }

    public int Capacity { get; }
    public int Count => _count;
    public bool IsEmpty => _count == 0;
    public bool IsFull => _count >= Capacity;

    /// <summary>The written region, as a span for zero-copy iteration.</summary>
    public Span<T> Items => _array is null ? [] : _array.AsSpan(0, _count);
    public ReadOnlyMemory<T> ItemsMemory => _array is null ? ReadOnlyMemory<T>.Empty : new ReadOnlyMemory<T>(_array, 0, _count);

    /// <summary>The remaining free region, for readers filling the chunk.</summary>
    public Span<T> Free => _array!.AsSpan(_count, Capacity - _count);

    public void Add(T item)
    {
        if (_count >= Capacity)
        {
            throw new InvalidOperationException($"Chunk is full (capacity {Capacity}).");
        }

        _array![_count++] = item;
    }

    public void AddRange(Span<T> items)
    {
        if (items.Length > Capacity - _count)
        {
            throw new InvalidOperationException("Chunk overflow.");
        }

        items.CopyTo(Free);
        _count += items.Length;
    }

    public void Clear() => _count = 0;

    public void Dispose()
    {
        if (_array is not null)
        {
            System.Buffers.ArrayPool<T>.Shared.Return(_array, clearArray: !typeof(T).IsValueType);
            _array = null;
        }

        _count = 0;
        GC.SuppressFinalize(this);
    }
}

/// <summary>Chunk life-cycle: fill, write, commit, close. The step loop drives it.</summary>
public interface IChunkProvider<T>
{
    /// <summary>
    /// Reads items into <paramref name="chunk"/> until it is full or input is exhausted.
    /// Returns true when at least one item was read.
    /// </summary>
    ValueTask<bool> ReadAsync(Chunk<T> chunk, CancellationToken cancellationToken);

    /// <summary>Hands the full chunk to the writer.</summary>
    ValueTask WriteAsync(Chunk<T> chunk, CancellationToken cancellationToken);

    /// <summary>Commits the chunk (transaction flush + checkpoint).</summary>
    ValueTask CommitAsync(Chunk<T> chunk, CancellationToken cancellationToken);

    /// <summary>Releases resources at end of step.</summary>
    ValueTask CloseAsync(CancellationToken cancellationToken);
}