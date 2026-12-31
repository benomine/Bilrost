using System.Data;
using System.Data.Common;

using MySqlConnector;

namespace Bilrost.Data.MariaDb;

/// <summary>
/// MariaDB connection factory built from a connection string or from a caller-owned
/// <see cref="MySqlDataSource"/>. Each call returns a fresh, opened <see cref="MySqlConnection"/>; the
/// caller owns and disposes it. The schema initializer and the job repository open one connection per
/// operation, so the pool behind the data source governs connection reuse; no session commands are
/// applied on open. MariaDB speaks the MySQL protocol, so the same <c>MySqlConnector</c> source serves
/// both engines.
/// </summary>
public sealed class MariaDbConnectionFactory : IConnectionFactory
{
    private readonly MySqlDataSource _dataSource;

    /// <summary>Creates a factory for the given MariaDB connection string
    /// (e.g. <c>Server=localhost;Port=3306;Database=bilrost;User Id=bilrost;Password=bilrost</c>),
    /// and builds the pool from it.</summary>
    public MariaDbConnectionFactory(string connectionString)
    {
        ArgumentException.ThrowIfNullOrEmpty(connectionString);
        _dataSource = new MySqlDataSource(connectionString);
    }

    /// <summary>Creates a factory for the given MySqlConnector data source.</summary>
    public MariaDbConnectionFactory(MySqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <summary>The connection source the factory opens connections from: the instance passed in,
    /// or the one built from the connection string. Sharing it with application code means one pool.</summary>
    public MySqlDataSource DataSource => _dataSource;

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
