using System.Data;
using System.Data.Common;

using Npgsql;

namespace Bilrost.Data.Postgres;

/// <summary>
/// PostgreSQL connection factory built from a connection string. Each call returns a fresh, opened
/// <see cref="NpgsqlConnection"/>; the caller owns and disposes it. Npgsql pools connections, so
/// opening is cheap and the schema initializer / repository can open one per operation.
/// </summary>
public sealed class PostgresConnectionFactory : IConnectionFactory
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Creates a factory for the given Npgsql connection string.</summary>
    public PostgresConnectionFactory(string connectionString)
    {
        ArgumentException.ThrowIfNullOrEmpty(connectionString);
        _dataSource = NpgsqlDataSource.Create(connectionString);
    }

    /// <summary>Creates a factory for the given Npgsql datasource.</summary>
    public PostgresConnectionFactory(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <summary>The connection source the factory opens connections from: the instance passed in,
    /// or the one built from the connection string. Sharing it with application code means one pool.</summary>
    public NpgsqlDataSource DataSource => _dataSource;

    /// <inheritdoc/>
    public DbConnection GetConnection()
    {
        var connection = _dataSource.CreateConnection();
        if (connection.State != ConnectionState.Open)
        {
            connection.Open();
        }

        return connection;
    }

    /// <inheritdoc/>
    public async ValueTask<DbConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

        return connection;
    }
}