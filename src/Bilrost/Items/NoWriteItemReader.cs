namespace Bilrost.Items;

/// <summary>
/// Spring's "no write" flavour: wraps a reader, counts the reads, and never writes. Use it
/// for count-only steps (verification, digest, load) where the chunk is counted as read and
/// committed without a writer.
/// </summary>
/// <typeparam name="T">The item type read by the wrapped reader.</typeparam>
public sealed class NoWriteItemReader<T> : IItemReader<T>
{
    private readonly IItemReader<T> _inner;
    private long _reads;

    /// <summary>Wraps a reader and counts the successful (non-null) reads.</summary>
    public NoWriteItemReader(IItemReader<T> inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
    }

    /// <summary>Number of items read so far; writes are never counted.</summary>
    public long Reads => _reads;

    /// <inheritdoc />
    public async ValueTask<T?> ReadAsync(CancellationToken cancellationToken)
    {
        var item = await _inner.ReadAsync(cancellationToken).ConfigureAwait(false);
        if (item is not null)
        {
            _reads++;
        }

        return item;
    }

    /// <summary>Restores the wrapped reader's cursor when it supports resumability.</summary>
    public void Restore(ExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        switch (_inner)
        {
            case FlatFileItemReader<T> flat:
                flat.Restore(context);
                break;
            case PagedItemReader<T> paged:
                paged.Restore(context);
                break;
            case MemoryItemReader<T> memory:
                memory.Restore(context);
                break;
            default:
                break;
        }
    }

    /// <summary>Saves the wrapped reader's cursor when it supports resumability.</summary>
    public void Save(ExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        switch (_inner)
        {
            case FlatFileItemReader<T> flat:
                flat.Save(context);
                break;
            case PagedItemReader<T> paged:
                paged.Save(context);
                break;
            case MemoryItemReader<T> memory:
                memory.Save(context);
                break;
            default:
                break;
        }
    }
}