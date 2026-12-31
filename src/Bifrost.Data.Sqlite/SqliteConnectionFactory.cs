using System.Data;
using System.Data.Common;

using Microsoft.Data.Sqlite;

namespace Bifrost.Data.Sqlite;

/// <summary>
/// SQLite connection factory built from a connection string. Each call returns a fresh, opened
/// <see cref="SqliteConnection"/>; the caller owns and disposes it. The schema initializer and the
/// job repository open one connection per operation, so the three tuning pragmas are applied on every
/// open: <c>journal_mode = WAL</c> (readers never block the writer), <c>busy_timeout = 5000</c>
/// (writers retry for five seconds instead of failing with SQLITE_BUSY), and
/// <c>foreign_keys = ON</c> (the batch foreign keys are enforced, as SQLite leaves them off by default).
/// The pragmas are executed as short commands after opening rather than through connection-string
/// keywords, so the behaviour does not depend on provider keyword support.
/// </summary>
public sealed class SqliteConnectionFactory : IConnectionFactory
{
    private readonly string _connectionString;

    /// <summary>Creates a factory for the given SQLite connection string (e.g. <c>Data Source=batch.db</c>).</summary>
    public SqliteConnectionFactory(string connectionString)
        => _connectionString = ValidateConnectionString(connectionString);

    /// <inheritdoc/>
    public DbConnection GetConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        if (connection.State != ConnectionState.Open)
        {
            connection.Open();
        }

        ApplyPragmas(connection);
        return connection;
    }

    /// <inheritdoc/>
    public async ValueTask<DbConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

        await ApplyPragmasAsync(connection, cancellationToken).ConfigureAwait(false);
        return connection;
    }

    private static string ValidateConnectionString(string connectionString)
    {
        ArgumentException.ThrowIfNullOrEmpty(connectionString);
        return connectionString;
    }

    /// <summary>Runs the three pragmas on an opened connection as one short command.</summary>
    private static void ApplyPragmas(SqliteConnection connection)
    {
        var command = connection.CreateCommand();
        try
        {
            command.CommandText = Pragmas;
            command.ExecuteNonQuery();
        }
        finally
        {
            command.Dispose();
        }
    }

    /// <summary>Runs the three pragmas asynchronously on an opened connection as one short command.</summary>
    private static async ValueTask ApplyPragmasAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        var command = connection.CreateCommand();
        try
        {
            command.CommandText = Pragmas;
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            command.Dispose();
        }
    }

    /// <summary>Pragma script applied after every open: WAL journal, five-second busy timeout, enforced foreign keys.</summary>
    private const string Pragmas = "PRAGMA journal_mode = WAL; PRAGMA busy_timeout = 5000; PRAGMA foreign_keys = ON;";
}