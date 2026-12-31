namespace Bilrost.Items;

using System.Data.Common;

/// <summary>
/// Parameterized database writer. The SQL text is cached at construction and the
/// <see cref="DbParameter"/> array is allocated once when the command is created; every
/// item rewrites the parameter values through a <see cref="Span{T}"/> slice (never
/// <c>AddWithValue</c>), then executes with <c>ExecuteNonQueryAsync</c> on the same open
/// connection and transaction. No SQL is built per chunk, no command re-created per item.
/// </summary>
/// <typeparam name="T">The item type to persist.</typeparam>
public sealed class DbBatchItemWriter<T> : IItemWriter<T>, IDisposable, IAsyncDisposable
{
    private readonly Func<DbConnection> _connectionFactory;
    private readonly Func<DbConnection, DbParameter[]> _parameterFactory;
    private readonly Action<T, Span<DbParameter>> _bind;
    private readonly string _sql;
    private readonly bool _transactional;

    private DbConnection? _connection;
    private DbCommand? _command;
    private DbTransaction? _transaction;
    private DbParameter[]? _parameters;
    private long _rowsAffected;
    private bool _open;
    private bool _disposed;

    /// <summary>
    /// Creates a writer for one parameterized statement.
    /// </summary>
    /// <param name="connectionFactory">Opens the connection once for the step.</param>
    /// <param name="sql">Statement text, cached once (must not be rebuilt per chunk).</param>
    /// <param name="parameterFactory">
    /// Creates the named parameters once on the connection; the array is reused for every
    /// item. Values are set by the binder.
    /// </param>
    /// <param name="bind">Rewrites the parameter values from one item (span-slice access).</param>
    /// <param name="transactional">When true, a transaction is opened on the connection.</param>
    public DbBatchItemWriter(
        Func<DbConnection> connectionFactory,
        string sql,
        Func<DbConnection, DbParameter[]> parameterFactory,
        Action<T, Span<DbParameter>> bind,
        bool transactional = true)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        ArgumentNullException.ThrowIfNull(parameterFactory);
        ArgumentNullException.ThrowIfNull(bind);

        _connectionFactory = connectionFactory;
        _sql = sql;
        _parameterFactory = parameterFactory;
        _bind = bind;
        _transactional = transactional;
    }

    /// <summary>Total rows affected across all committed chunks.</summary>
    public long RowsAffected => _rowsAffected;

    /// <inheritdoc />
    public async ValueTask WriteAsync(ReadOnlyMemory<T> items, CancellationToken cancellationToken)
    {
        await EnsureOpenAsync(cancellationToken).ConfigureAwait(false);

        var command = _command!;
        var parameters = _parameters!;
        for (int i = 0; i < items.Length; i++)
        {
            // Both spans are built inside this synchronous statement: nothing is kept
            // across the await below. Parameter objects are reused, values rewritten.
            _bind(items.Span[i], parameters.AsSpan());
            _rowsAffected += await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Commits the current chunk's transaction and starts the next one; the connection
    /// stays open, the command and parameters are kept.
    /// </summary>
    public async ValueTask CommitAsync(CancellationToken cancellationToken)
    {
        if (_transaction is null)
        {
            return;
        }

        await _transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        _transaction.Dispose();
        _transaction = _transactional && _connection is not null ? _connection.BeginTransaction() : null;
        if (_command is not null)
        {
            // La commande réutilisée d'un chunk à l'autre doit pointer sur la nouvelle
            // transaction, sinon l'exécution échoue côté provider.
            _command.Transaction = _transaction;
        }
    }

    private async ValueTask EnsureOpenAsync(CancellationToken cancellationToken)
    {
        if (_open)
        {
            return;
        }

        _connection = _connectionFactory();
        await _connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        var command = _connection.CreateCommand();
        command.CommandText = _sql;
        _parameters = _parameterFactory(_connection);
        for (int i = 0; i < _parameters.Length; i++)
        {
            command.Parameters.Add(_parameters[i]);
        }

        _command = command;
        if (_transactional)
        {
            _transaction = _connection.BeginTransaction();
            command.Transaction = _transaction;
        }

        _open = true;
    }

    /// <summary>Rolls back any pending transaction and closes the connection.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _transaction?.Rollback();
        _transaction?.Dispose();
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

        if (_transaction is not null)
        {
            await _transaction.RollbackAsync().ConfigureAwait(false);
            _transaction.Dispose();
        }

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