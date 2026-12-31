using System.Data;
using System.Data.Common;

using MySqlConnector;

namespace Bilrost.Data.MySql;

/// <summary>
/// MySQL/MariaDB connection factory built from a connection string. Each call returns a fresh, opened
/// <see cref="MySqlConnection"/>; the caller owns and disposes it. The schema initializer and the job
/// repository open one connection per operation, so pooling settings in the connection string
/// (<c>Pooling=True</c>) govern connection reuse; no session commands are applied on open.
/// </summary>
public sealed class MySqlConnectionFactory : IConnectionFactory
{
    private readonly string _connectionString;

    /// <summary>Creates a factory for the given MySQL connection string
    /// (e.g. <c>Server=localhost;Port=3306;Database=bilrost;User Id=bilrost;Password=bilrost</c>).</summary>
    public MySqlConnectionFactory(string connectionString)
        => _connectionString = ValidateConnectionString(connectionString);

    /// <inheritdoc/>
    public DbConnection GetConnection()
    {
        var connection = new MySqlConnection(_connectionString);
        if (connection.State != ConnectionState.Open)
        {
            connection.Open();
        }

        return connection;
    }

    /// <inheritdoc/>
    public async ValueTask<DbConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = new MySqlConnection(_connectionString);
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

        return connection;
    }

    private static string ValidateConnectionString(string connectionString)
    {
        ArgumentException.ThrowIfNullOrEmpty(connectionString);
        return connectionString;
    }
}