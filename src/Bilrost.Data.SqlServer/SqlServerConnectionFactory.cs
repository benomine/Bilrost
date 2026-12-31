using System.Data;
using System.Data.Common;

using Microsoft.Data.SqlClient;

namespace Bilrost.Data.SqlServer;

/// <summary>
/// SQL Server connection factory built from a connection string. Each call returns a fresh, opened
/// <see cref="SqlConnection"/>; the caller owns and disposes it. <c>Microsoft.Data.SqlClient</c>
/// pools connections, so opening is cheap and the schema initializer / job repository can open one
/// per operation without holding a connection between statements.
/// </summary>
public sealed class SqlServerConnectionFactory : IConnectionFactory
{
    private readonly string _connectionString;

    /// <summary>Creates a factory for the given SQL Server connection string.</summary>
    public SqlServerConnectionFactory(string connectionString)
    {
        ArgumentException.ThrowIfNullOrEmpty(connectionString);
        _connectionString = connectionString;
    }

    /// <inheritdoc/>
    public DbConnection GetConnection()
    {
        var connection = new SqlConnection(_connectionString);
        if (connection.State != ConnectionState.Open)
        {
            connection.Open();
        }

        return connection;
    }

    /// <inheritdoc/>
    public async ValueTask<DbConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = new SqlConnection(_connectionString);
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

        return connection;
    }
}