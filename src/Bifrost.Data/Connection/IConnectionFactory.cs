using System.Data;
using System.Data.Common;

namespace Bifrost.Data;

/// <summary>
/// Supplies <see cref="DbConnection"/> instances to the job repository and schema initializer.
/// Dialect-neutral: providers implement it with their concrete <c>DbConnection</c> type.
/// </summary>
public interface IConnectionFactory
{
    /// <summary>Returns a connection, opened synchronously.</summary>
    DbConnection GetConnection();

    /// <summary>Returns a connection, opened asynchronously; the caller owns and must dispose it.</summary>
    ValueTask<DbConnection> OpenConnectionAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Connection factory built from a connection string plus a provider-supplied creation delegate,
/// so a provider can implement <see cref="IConnectionFactory"/> in a few lines.
/// </summary>
public sealed class ConnectionStringConnectionFactory : IConnectionFactory
{
    private readonly Func<string, DbConnection> _connectionFactory;
    private readonly string _connectionString;

    public ConnectionStringConnectionFactory(Func<string, DbConnection> connectionFactory, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ArgumentException.ThrowIfNullOrEmpty(connectionString);
        _connectionFactory = connectionFactory;
        _connectionString = connectionString;
    }

    /// <inheritdoc/>
    public DbConnection GetConnection()
    {
        var connection = _connectionFactory(_connectionString);
        if (connection.State != ConnectionState.Open)
        {
            connection.Open();
        }

        return connection;
    }

    /// <inheritdoc/>
    public async ValueTask<DbConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = _connectionFactory(_connectionString);
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

        return connection;
    }
}

/// <summary>
/// Connection factory that delegates to caller-provided lambdas; handy for pooled,
/// Aspire-managed, or test fixtures where the connection lifecycle is external.
/// </summary>
public sealed class DelegatingConnectionFactory : IConnectionFactory
{
    private readonly Func<DbConnection> _get;
    private readonly Func<CancellationToken, ValueTask<DbConnection>> _open;

    public DelegatingConnectionFactory(Func<DbConnection> get, Func<CancellationToken, ValueTask<DbConnection>> open)
    {
        ArgumentNullException.ThrowIfNull(get);
        ArgumentNullException.ThrowIfNull(open);
        _get = get;
        _open = open;
    }

    /// <inheritdoc/>
    public DbConnection GetConnection() => _get();

    /// <inheritdoc/>
    public ValueTask<DbConnection> OpenConnectionAsync(CancellationToken cancellationToken) => _open(cancellationToken);
}