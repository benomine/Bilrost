namespace Bilrost.Items;

using System.Data.Common;

/// <summary>
/// Keyset-paginated database reader. A connection is opened once from a factory; each page
/// is a command built from the last key seen (no OFFSET), read row by row through
/// <see cref="M:System.Data.Common.DbDataReader.ReadAsync(System.Threading.CancellationToken)"/>, so no list is allocated per page. The last key is
/// persisted in the <see cref="ExecutionContext"/> for restart.
/// </summary>
/// <typeparam name="T">The item type produced from each row.</typeparam>
public sealed class PagedItemReader<T> : IItemReader<T>, IDisposable, IAsyncDisposable
{
    /// <summary>ExecutionContext key holding the last seen key values.</summary>
    public const string KeysetCursorKey = "batch.reader.keyset";

    private const char KeySeparator = '\u0001';

    private readonly Func<DbConnection> _connectionFactory;
    private readonly Func<DbConnection, object?[], DbCommand> _commandFactory;
    private readonly Func<DbDataReader, T> _itemFactory;
    private readonly int[] _keyOrdinals;
    private readonly int _pageSize;

    private readonly object?[] _keyScratch;
    private DbConnection? _connection;
    private DbCommand? _command;
    private DbDataReader? _reader;
    private object?[]? _lastKey;
    private int _rowsInPage;
    private bool _exhausted;
    private bool _disposed;

    /// <summary>
    /// Creates a keyset reader.
    /// </summary>
    /// <param name="connectionFactory">Opens the connection once per step.</param>
    /// <param name="commandFactory">
    /// Builds the page command from the connection and the last key seen (empty array on
    /// the first page). The key array is a reused scratch buffer: bind parameter values
    /// inside the factory, do not capture the array beyond the call.
    /// </param>
    /// <param name="itemFactory">Maps the current reader row to an item.</param>
    /// <param name="keyOrdinals">Column ordinals forming the keyset key.</param>
    /// <param name="pageSize">Rows fetched per page.</param>
    public PagedItemReader(
        Func<DbConnection> connectionFactory,
        Func<DbConnection, object?[], DbCommand> commandFactory,
        Func<DbDataReader, T> itemFactory,
        int[] keyOrdinals,
        int pageSize = 100)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ArgumentNullException.ThrowIfNull(commandFactory);
        ArgumentNullException.ThrowIfNull(itemFactory);
        ArgumentNullException.ThrowIfNull(keyOrdinals);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageSize);

        _connectionFactory = connectionFactory;
        _commandFactory = commandFactory;
        _itemFactory = itemFactory;
        _keyOrdinals = keyOrdinals;
        _pageSize = pageSize;
        _keyScratch = new object?[keyOrdinals.Length];
    }

    /// <summary>
    /// Key-independent overload: the command does not depend on the last key.
    /// </summary>
    public PagedItemReader(
        Func<DbConnection> connectionFactory,
        Func<DbConnection, DbCommand> commandFactory,
        Func<DbDataReader, T> itemFactory,
        int pageSize = 100)
        : this(connectionFactory, (connection, key) => commandFactory(connection), itemFactory, [], pageSize)
    {
    }

    /// <summary>Items handed out so far.</summary>
    public long ItemsRead { get; private set; }

    /// <inheritdoc />
    public async ValueTask<T?> ReadAsync(CancellationToken cancellationToken)
    {
        if (_exhausted)
        {
            return default;
        }

        if (_connection is null)
        {
            _connection = _connectionFactory();
            await _connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

        if (_reader is null)
        {
            await OpenPageAsync(cancellationToken).ConfigureAwait(false);
        }

        if (_rowsInPage >= _pageSize)
        {
            await CloseReaderAsync().ConfigureAwait(false);
            await OpenPageAsync(cancellationToken).ConfigureAwait(false);
        }

        var reader = _reader!;
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            await CloseReaderAsync().ConfigureAwait(false);
            _exhausted = true;
            return default;
        }

        var item = _itemFactory(reader);
        for (int i = 0; i < _keyOrdinals.Length; i++)
        {
            _keyScratch[i] = reader.GetValue(_keyOrdinals[i]);
        }

        _lastKey = _keyScratch;
        _rowsInPage++;
        ItemsRead++;
        return item;
    }

    /// <summary>
    /// Restores the last key from the context so the next page continues after the
    /// checkpoint.
    /// </summary>
    public void Restore(ExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        string value = context.GetAsString(KeysetCursorKey);
        if (!string.IsNullOrEmpty(value))
        {
            _lastKey = value.Split(KeySeparator);
        }
    }

    /// <summary>Persists the last key seen as a single string value.</summary>
    public void Save(ExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_lastKey is null || _lastKey.Length == 0)
        {
            return;
        }

        context.Put(KeysetCursorKey, BuildKeyString(_lastKey));
    }

    private async ValueTask OpenPageAsync(CancellationToken cancellationToken)
    {
        _command?.Dispose();
        _command = _commandFactory(_connection!, _lastKey ?? []);
        _reader = await _command!.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        _rowsInPage = 0;
    }

    private ValueTask CloseReaderAsync()
    {
        if (_reader is null)
        {
            return default;
        }

        var reader = _reader;
        _reader = null;
        return reader.DisposeAsync();
    }

    private static string BuildKeyString(object?[] key)
    {
        var builder = new System.Text.StringBuilder();
        for (int i = 0; i < key.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(KeySeparator);
            }

            builder.Append(key[i]?.ToString());
        }

        return builder.ToString();
    }

    /// <summary>Disposes the reader, command, and connection.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _reader?.Dispose();
        _command?.Dispose();
        _connection?.Close();
        _connection?.Dispose();
        _disposed = true;
        GC.SuppressFinalize(this);
    }

    /// <inheritdoc cref="IAsyncDisposable.DisposeAsync" />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        await CloseReaderAsync().ConfigureAwait(false);
        _command?.Dispose();
        if (_connection is not null)
        {
            await _connection.CloseAsync().ConfigureAwait(false);
            await _connection.DisposeAsync().ConfigureAwait(false);
        }

        _disposed = true;
        GC.SuppressFinalize(this);
    }
}