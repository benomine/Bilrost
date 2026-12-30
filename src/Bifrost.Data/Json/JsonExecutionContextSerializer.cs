using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Bifrost.Data;

/// <summary>
/// Allocation-conscious, source-generated (AOT-friendly) JSON serializer for
/// <see cref="ExecutionContext"/>. The wire format is a compact array of
/// <c>[name, type, value]</c> triples instead of a JSON object, which keeps the
/// persisted <c>SHORT_CONTEXT</c> small and skips all reflection metadata.
/// Type codes: 0 string, 1 int, 2 long, 3 double, 4 DateTime, 5 bool, 6 null, 7 other-as-string.
/// </summary>
public sealed class JsonExecutionContextSerializer : IExecutionContextSerializer
{
    /// <summary>Shared instance; the options and metadata are built once for the process.</summary>
    public static JsonExecutionContextSerializer Default { get; } = new();

    private static readonly ExecutionContextJsonContext Context = new();
    private static readonly JsonSerializerOptions Options = CreateOptions();
    private static readonly ExecutionContextJsonConverter Converter = new();

    /// <summary>
    /// Writes the wire format with <see cref="Utf8JsonWriter"/> directly into a buffer: no
    /// reflection, no intermediate string, no <c>Stream</c>. The AOT metadata context is
    /// registered so the assembly stays trim-friendly.
    /// </summary>
    private static void WriteTo(IBufferWriter<byte> destination, ExecutionContext context)
    {
        var writer = new Utf8JsonWriter(destination);
        try
        {
            Converter.Write(writer, context, Options);
            writer.Flush();
        }
        finally
        {
            writer.Dispose();
        }
    }

    private static ExecutionContext? ReadFrom(ReadOnlySpan<byte> utf8Json)
    {
        var reader = new Utf8JsonReader(utf8Json);
        // Le converter attend un reader déjà avancé sur le StartArray, comme dans JsonSerializer.
        if (!reader.Read())
        {
            return null;
        }

        return Converter.Read(ref reader, typeof(ExecutionContext), Options);
    }

    /// <inheritdoc/>
    public int GetByteCount(ExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var total = 2; // outer "[" and "]"
        foreach (var entry in context.Entries)
        {
            total += 2 + EntryByteCost(entry.Key, entry.Value);
        }

        return total;
    }

    /// <summary>Upper bound of the bytes one entry costs inside the array, including separators.</summary>
    public int EntryByteCost(string name, object value)
    {
        var cost = name.Length; // UTF-8 length of the key
        cost += 2;              // quotes
        cost += 2;              // type number + separator
        cost += value switch
        {
            string s => s.Length * 2 + 2,   // UTF-8 + escaping headroom
            DateTime => 64,                 // ISO-8601 round-trip with escaping
            int => 12,
            long => 24,
            double => 32,
            bool => 6,
            NullContextValue => 4,
            _ => 48,
        };

        return cost + 1; // entry separator
    }

    /// <inheritdoc/>
    public bool TrySerialize(ExecutionContext context, Span<byte> destination, out int bytesWritten)
    {
        ArgumentNullException.ThrowIfNull(context);
        var buffer = new PooledBufferWriter(destination.Length);
        try
        {
            WriteTo(buffer, context);
            var written = buffer.Written;
            if (written > destination.Length)
            {
                bytesWritten = 0;
                return false;
            }

            buffer.WrittenSpan.CopyTo(destination);
            bytesWritten = written;
            return true;
        }
        catch (JsonException)
        {
            bytesWritten = 0;
            return false;
        }
        finally
        {
            buffer.Dispose();
        }
    }

    /// <inheritdoc/>
    public int Serialize(ExecutionContext context, IBufferWriter<byte> destination)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(destination);

        var counter = new CountingBufferWriter(destination);
        WriteTo(counter, context);
        return counter.Written;
    }

    /// <summary>
    /// Writes as many entries as fit in <paramref name="maxBytes"/>, largest entries dropped last.
    /// Returns the number of bytes written. Entries that do not fit are omitted from the persisted context.
    /// </summary>
    public int SerializeBounded(ExecutionContext context, IBufferWriter<byte> destination, int maxBytes)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(destination);

        var cost = GetByteCount(context);
        if (cost <= maxBytes)
        {
            return Serialize(context, destination);
        }

        var trimmed = new ExecutionContext();
        var used = 2;
        foreach (var entry in context.Entries)
        {
            var entryCost = 2 + EntryByteCost(entry.Key, entry.Value);
            if (used + entryCost > maxBytes)
            {
                continue;
            }

            trimmed.Put(entry.Key, entry.Value);
            used += entryCost;
        }

        trimmed.Id = context.Id;
        return Serialize(trimmed, destination);
    }

    /// <inheritdoc/>
    public ExecutionContext? Deserialize(ReadOnlySpan<byte> utf8Json)
    {
        if (utf8Json.IsEmpty)
        {
            return null;
        }

        try
        {
            return ReadFrom(utf8Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <inheritdoc/>
    public ExecutionContext? Deserialize(string json)
    {
        if (string.IsNullOrEmpty(json))
        {
            return null;
        }

        var byteCount = Encoding.UTF8.GetByteCount(json);
        var buffer = ArrayPool<byte>.Shared.Rent(byteCount);
        try
        {
            var written = Encoding.UTF8.GetBytes(json, buffer);
            return ReadFrom(buffer.AsSpan(0, written));
        }
        catch (JsonException)
        {
            return null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            TypeInfoResolver = Context,
            Converters = { new ExecutionContextJsonConverter() },
        };

        return options;
    }

    /// <summary>Pooled byte buffer used by the span and writer paths; no intermediate string.</summary>
    private sealed class PooledBufferWriter : IBufferWriter<byte>, IDisposable
    {
        private byte[] _array;
        private int _index;

        public PooledBufferWriter(int capacity) => _array = ArrayPool<byte>.Shared.Rent(Math.Max(capacity, 64));

        public ReadOnlySpan<byte> WrittenSpan => _array.AsSpan(0, _index);

        public int Written => _index;

        public void Advance(int count) => _index += count;

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            Ensure(sizeHint);
            return _array.AsMemory(_index, _array.Length - _index);
        }

        public Span<byte> GetSpan(int sizeHint = 0)
        {
            Ensure(sizeHint);
            return _array.AsSpan(_index);
        }

        /// <summary>Grows the pooled array so at least the requested number of bytes are free.</summary>
        private void Ensure(int sizeHint)
        {
            var required = Math.Max(sizeHint, 1);
            if (_index + required > _array.Length)
            {
                var bigger = ArrayPool<byte>.Shared.Rent(_array.Length + required);
                _array.AsSpan(0, _index).CopyTo(bigger);
                ArrayPool<byte>.Shared.Return(_array);
                _array = bigger;
            }
        }

        public void Dispose() => ArrayPool<byte>.Shared.Return(_array);
    }

    /// <summary>Sentinel stored for JSON null values, so <see cref="ExecutionContext"/> stays non-null per key.</summary>
    internal sealed class NullContextValue
    {
        public static readonly NullContextValue Instance = new();
    }

    /// <summary>Counts bytes passing through an inner buffer writer.</summary>
    private sealed class CountingBufferWriter : IBufferWriter<byte>
    {
        private readonly IBufferWriter<byte> _inner;

        public CountingBufferWriter(IBufferWriter<byte> inner) => _inner = inner;

        public int Written { get; private set; }

        public void Advance(int count)
        {
            Written += count;
            _inner.Advance(count);
        }

        public Memory<byte> GetMemory(int sizeHint = 0) => _inner.GetMemory(sizeHint);

        public Span<byte> GetSpan(int sizeHint = 0) => _inner.GetSpan(sizeHint);
    }
}

/// <summary>
/// Reads and writes the <c>[[name,type,value],...]</c> array format with the low-level
/// <see cref="Utf8JsonReader"/> / <see cref="Utf8JsonWriter"/> APIs: no intermediate
/// <c>string</c> per entry beyond the key and string values.
/// </summary>
public sealed class ExecutionContextJsonConverter : JsonConverter<ExecutionContext>
{
    /// <inheritdoc/>
    public override ExecutionContext Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var context = new ExecutionContext();
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException("Execution context payload must be a JSON array.");
        }

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
            {
                break;
            }

            if (reader.TokenType != JsonTokenType.StartArray)
            {
                throw new JsonException("Each execution context entry must be a JSON array.");
            }

            reader.Read();
            var key = reader.GetString() ?? throw new JsonException("An entry must carry a key.");
            reader.Read();
            var type = reader.GetInt32();
            reader.Read();
            var value = ReadValue(ref reader, type);
            reader.Read(); // consume the entry's EndArray

            if (value is not null)
            {
                context.Put(key, value);
            }
        }

        return context;
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, ExecutionContext value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var entry in value.Entries)
        {
            writer.WriteStartArray();
            writer.WriteStringValue(entry.Key);
            writer.WriteNumberValue(TypeCodeOf(entry.Value));
            WriteValue(writer, entry.Value);
            writer.WriteEndArray();
        }

        writer.WriteEndArray();
    }

    private static object? ReadValue(ref Utf8JsonReader reader, int type)
    {
        switch (type)
        {
            case 0:
            case 7:
                return reader.GetString();
            case 1:
                return reader.GetInt32();
            case 2:
                return reader.GetInt64();
            case 3:
                return reader.GetDouble();
            case 4:
                var text = reader.GetString() ?? throw new JsonException("A DateTime entry must carry text.");
                return DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
            case 5:
                return reader.GetBoolean();
            case 6:
                return JsonExecutionContextSerializer.NullContextValue.Instance;
            default:
                return null;
        }
    }

    private static int TypeCodeOf(object value) => value switch
    {
        string => 0,
        int => 1,
        long => 2,
        double => 3,
        DateTime => 4,
        bool => 5,
        JsonExecutionContextSerializer.NullContextValue => 6,
        _ => 7,
    };

    private static void WriteValue(Utf8JsonWriter writer, object value)
    {
        switch (value)
        {
            case string s:
                writer.WriteStringValue(s);
                break;
            case int i:
                writer.WriteNumberValue(i);
                break;
            case long l:
                writer.WriteNumberValue(l);
                break;
            case double d:
                writer.WriteNumberValue(d);
                break;
            case DateTime dt:
                writer.WriteStringValue(dt.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
                break;
            case bool b:
                writer.WriteBooleanValue(b);
                break;
            case JsonExecutionContextSerializer.NullContextValue:
                writer.WriteNullValue();
                break;
            default:
                writer.WriteStringValue(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture));
                break;
        }
    }
}