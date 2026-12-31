using Bifrost.Data.MySql;
using Bifrost.Data.Postgres;
using Bifrost.Data.Sqlite;
using Bifrost.Data.SqlServer;
using Bifrost.Extensions.DependencyInjection;

namespace Bifrost.Aspire;

/// <summary>
/// Connection-name based provider registrations, the Aspire convention: the connection string is
/// read from the <c>ConnectionStrings</c> configuration section by name, which is how an Aspire
/// AppHost injects a resource connection string into a service. The provider modules define the
/// direct <c>UsePostgres(connectionString)</c> form; these <c>...ByConnection</c> overloads take the
/// connection <em>name</em>, so the two never collide.
/// <code>
/// builder.Services.AddBifrost(x =&gt; x.UsePostgresByConnection("bifrost").AddJobWorker&lt;ImportJob&gt;());
/// </code>
/// </summary>
public static class BifrostAspireConnectionExtensions
{
    /// <summary>Registers the PostgreSQL provider for the connection string named <paramref name="connectionName"/>.</summary>
    public static BifrostBuilder UsePostgresByConnection(this BifrostBuilder builder, string connectionName, string schemaName = "bifrost")
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UseRelational(new PostgresRelationalRegistrar(), builder.GetBatchConnectionString(connectionName), schemaName);
    }

    /// <summary>Registers the SQL Server provider for the connection string named <paramref name="connectionName"/>.</summary>
    public static BifrostBuilder UseSqlServerByConnection(this BifrostBuilder builder, string connectionName, string schemaName = "bifrost")
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UseRelational(new SqlServerRelationalRegistrar(), builder.GetBatchConnectionString(connectionName), schemaName);
    }

    /// <summary>Registers the SQLite provider for the connection string named <paramref name="connectionName"/>.</summary>
    public static BifrostBuilder UseSqliteByConnection(this BifrostBuilder builder, string connectionName, string schemaName = "bifrost")
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UseRelational(new SqliteRelationalRegistrar(), builder.GetBatchConnectionString(connectionName), schemaName);
    }

    /// <summary>Registers the MySQL / MariaDB provider for the connection string named <paramref name="connectionName"/>.</summary>
    public static BifrostBuilder UseMySqlByConnection(this BifrostBuilder builder, string connectionName, string schemaName = "bifrost")
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UseRelational(new MySqlRelationalRegistrar(), builder.GetBatchConnectionString(connectionName), schemaName);
    }

    /// <summary>MariaDB flavour of <see cref="UseMySqlByConnection"/> (same driver, same dialect).</summary>
    public static BifrostBuilder UseMariaDbByConnection(this BifrostBuilder builder, string connectionName, string schemaName = "bifrost")
        => builder.UseMySqlByConnection(connectionName, schemaName);
}