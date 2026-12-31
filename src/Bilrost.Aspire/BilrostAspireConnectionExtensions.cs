using Bilrost.Data.MySql;
using Bilrost.Data.Postgres;
using Bilrost.Data.Sqlite;
using Bilrost.Data.SqlServer;
using Bilrost.Extensions.DependencyInjection;

namespace Bilrost.Aspire;

/// <summary>
/// Connection-name based provider registrations, the Aspire convention: the connection string is
/// read from the <c>ConnectionStrings</c> configuration section by name, which is how an Aspire
/// AppHost injects a resource connection string into a service. The provider modules define the
/// direct <c>UsePostgres(connectionString)</c> form; these <c>...ByConnection</c> overloads take the
/// connection <em>name</em>, so the two never collide.
/// <code>
/// builder.Services.AddBilrost(x =&gt; x.UsePostgresByConnection("bilrost").AddJobWorker&lt;ImportJob&gt;());
/// </code>
/// </summary>
public static class BilrostAspireConnectionExtensions
{
    /// <summary>Registers the PostgreSQL provider for the connection string named <paramref name="connectionName"/>.</summary>
    public static BilrostBuilder UsePostgresByConnection(this BilrostBuilder builder, string connectionName, string schemaName = "bilrost")
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UseRelational(new PostgresRelationalRegistrar(), builder.GetBatchConnectionString(connectionName), schemaName);
    }

    /// <summary>Registers the SQL Server provider for the connection string named <paramref name="connectionName"/>.</summary>
    public static BilrostBuilder UseSqlServerByConnection(this BilrostBuilder builder, string connectionName, string schemaName = "bilrost")
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UseRelational(new SqlServerRelationalRegistrar(), builder.GetBatchConnectionString(connectionName), schemaName);
    }

    /// <summary>Registers the SQLite provider for the connection string named <paramref name="connectionName"/>.</summary>
    public static BilrostBuilder UseSqliteByConnection(this BilrostBuilder builder, string connectionName, string schemaName = "bilrost")
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UseRelational(new SqliteRelationalRegistrar(), builder.GetBatchConnectionString(connectionName), schemaName);
    }

    /// <summary>Registers the MySQL / MariaDB provider for the connection string named <paramref name="connectionName"/>.</summary>
    public static BilrostBuilder UseMySqlByConnection(this BilrostBuilder builder, string connectionName, string schemaName = "bilrost")
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UseRelational(new MySqlRelationalRegistrar(), builder.GetBatchConnectionString(connectionName), schemaName);
    }

    /// <summary>MariaDB flavour of <see cref="UseMySqlByConnection"/> (same driver, same dialect).</summary>
    public static BilrostBuilder UseMariaDbByConnection(this BilrostBuilder builder, string connectionName, string schemaName = "bilrost")
        => builder.UseMySqlByConnection(connectionName, schemaName);
}