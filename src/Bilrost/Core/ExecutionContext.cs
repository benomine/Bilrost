namespace Bifrost;

/// <summary>
/// Mutable key/value bag attached to a job or step execution, persisted by the job repository.
/// Keys are compared case-insensitively, matching Spring's ExecutionContext.
/// </summary>
public sealed class ExecutionContext
{
    private readonly Dictionary<string, object> _data;

    public ExecutionContext()
    {
        _data = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        IsReadOnly = false;
    }

    public ExecutionContext(IDictionary<string, object> data, long id = 0)
    {
        _data = new Dictionary<string, object>(data, StringComparer.OrdinalIgnoreCase);
        Id = id;
        IsReadOnly = false;
    }

    /// <summary>Identifier of the persisted row this context was loaded from.</summary>
    public long Id { get; set; }

    /// <summary>Set once the execution is committed; a read-only context rejects writes.</summary>
    public bool IsReadOnly { get; set; }

    public int Size => _data.Count;
    public ICollection<string> Keys => _data.Keys;
    public ICollection<object> Values => _data.Values;

    public void Put(string key, object value)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(value);
        CheckWritable();
        _data[key] = value;
    }

    public void PutAll(ExecutionContext other)
    {
        CheckWritable();
        foreach (var kv in other.Entries)
        {
            _data[kv.Key] = kv.Value;
        }
    }

    public object? Get(string key) => _data.TryGetValue(key, out var v) ? v : null;

    public bool Contains(string key) => _data.ContainsKey(key);

    public void Remove(string key)
    {
        CheckWritable();
        _data.Remove(key);
    }

    public void Clear()
    {
        CheckWritable();
        _data.Clear();
    }

    public IEnumerable<KeyValuePair<string, object>> Entries => _data;

    public string GetAsString(string key, string defaultValue = "") => Get(key) is string s ? s : defaultValue;
    public int GetAsInt(string key, int defaultValue = 0) => Get(key) is int i ? i : Convert.ToInt32(Get(key) ?? defaultValue);
    public long GetAsLong(string key, long defaultValue = 0L) => Get(key) is long l ? l : Convert.ToInt64(Get(key) ?? defaultValue);
    public double GetAsDouble(string key, double defaultValue = 0d) => Get(key) is double d ? d : Convert.ToDouble(Get(key) ?? defaultValue);
    public DateTime GetAsDateTime(string key, DateTime defaultValue = default) => Get(key) is DateTime dt ? dt : defaultValue;

    /// <summary>Deep copy used when a snapshot is taken before a chunk commit.</summary>
    public ExecutionContext Snapshot()
    {
        var copy = new ExecutionContext(new Dictionary<string, object>(_data), Id)
        {
            IsReadOnly = IsReadOnly
        };
        return copy;
    }

    private void CheckWritable()
    {
        if (IsReadOnly)
        {
            throw new InvalidOperationException("ExecutionContext is read-only.");
        }
    }
}

/// <summary>
/// Serializes an <see cref="ExecutionContext"/> to UTF-8 JSON. Implementations must be
/// allocation-conscious: the fast path writes into a caller-provided span or buffer writer.
/// </summary>
public interface IExecutionContextSerializer
{
    /// <summary>Upper bound on the byte count needed for <paramref name="context"/>; used to size buffers.</summary>
    int GetByteCount(ExecutionContext context);

    /// <summary>Writes JSON into <paramref name="destination"/>. Returns false when the span is too small.</summary>
    bool TrySerialize(ExecutionContext context, Span<byte> destination, out int bytesWritten);

    /// <summary>Writes JSON into a pooled buffer writer, returning the number of bytes written.</summary>
    int Serialize(ExecutionContext context, System.Buffers.IBufferWriter<byte> destination);

    /// <summary>Parses UTF-8 JSON; returns null when the payload is empty or malformed.</summary>
    ExecutionContext? Deserialize(ReadOnlySpan<byte> utf8Json);

    ExecutionContext? Deserialize(string json);
}