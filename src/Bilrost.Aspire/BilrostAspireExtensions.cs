using Aspire.Microsoft.Data.SqlClient;
using Aspire.Npgsql;

using Bifrost.Data;
using Bifrost.Data.MySql;
using Bifrost.Data.Postgres;
using Bifrost.Data.Sqlite;
using Bifrost.Data.SqlServer;
using Bifrost.Extensions.DependencyInjection;
using Bifrost.Telemetry;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Bifrost.Aspire;

/// <summary>
/// One-call Aspire registration for a Bifrost service. Each method wires the Aspire client
/// component for the provider when one exists (OpenTelemetry tracing and the provider health
/// check), then registers the matching Bifrost relational provider, the startup schema
/// initialisation, Bifrost telemetry, the job-store health check, and the jobs.
/// <code>
/// builder.AddBifrostPostgres("bifrost", configure: x =&gt; x.UseChunkSize(1000).AddJobWorker&lt;ImportJob&gt;());
/// </code>
/// </summary>
public static class BifrostAspireExtensions
{
    /// <summary>PostgreSQL: Aspire <c>AddNpgsqlDataSource</c> + Bifrost relational registration.</summary>
    public static IHostApplicationBuilder AddBifrostPostgres(
        this IHostApplicationBuilder builder,
        string connectionName,
        string schemaName = "bifrost",
        Action<BifrostBuilder>? configure = null,
        Action<NpgsqlSettings>? configureSettings = null,
        bool healthCheck = true)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddNpgsqlDataSource(connectionName, configureSettings);
        return AddCore(builder, connectionName, schemaName, new PostgresRelationalRegistrar(), configure, healthCheck);
    }

    /// <summary>SQL Server: Aspire <c>AddSqlServerClient</c> + Bifrost relational registration.</summary>
    public static IHostApplicationBuilder AddBifrostSqlServer(
        this IHostApplicationBuilder builder,
        string connectionName,
        string schemaName = "bifrost",
        Action<BifrostBuilder>? configure = null,
        Action<MicrosoftDataSqlClientSettings>? configureSettings = null,
        bool healthCheck = true)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddSqlServerClient(connectionName, configureSettings);
        return AddCore(builder, connectionName, schemaName, new SqlServerRelationalRegistrar(), configure, healthCheck);
    }

    /// <summary>MySQL / MariaDB: Bifrost relational registration (no Aspire client component exists).</summary>
    public static IHostApplicationBuilder AddBifrostMySql(
        this IHostApplicationBuilder builder,
        string connectionName,
        string schemaName = "bifrost",
        Action<BifrostBuilder>? configure = null,
        bool healthCheck = true)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return AddCore(builder, connectionName, schemaName, new MySqlRelationalRegistrar(), configure, healthCheck);
    }

    /// <summary>MariaDB flavour of <see cref="AddBifrostMySql"/>.</summary>
    public static IHostApplicationBuilder AddBifrostMariaDb(
        this IHostApplicationBuilder builder,
        string connectionName,
        string schemaName = "bifrost",
        Action<BifrostBuilder>? configure = null,
        bool healthCheck = true)
        => builder.AddBifrostMySql(connectionName, schemaName, configure, healthCheck);

    /// <summary>SQLite: Bifrost relational registration (no Aspire client component exists).</summary>
    public static IHostApplicationBuilder AddBifrostSqlite(
        this IHostApplicationBuilder builder,
        string connectionName,
        string schemaName = "bifrost",
        Action<BifrostBuilder>? configure = null,
        bool healthCheck = true)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return AddCore(builder, connectionName, schemaName, new SqliteRelationalRegistrar(), configure, healthCheck);
    }

    /// <summary>In-memory registration: no database, no schema, telemetry and jobs only.</summary>
    public static IHostApplicationBuilder AddBifrostInMemory(
        this IHostApplicationBuilder builder,
        Action<BifrostBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddBifrostTelemetry();
        builder.Services.AddBifrost(builder.Configuration, b =>
        {
            b.UseInMemory();
            b.AddTelemetry();
            configure?.Invoke(b);
        });

        return builder;
    }

    private static IHostApplicationBuilder AddCore(
        IHostApplicationBuilder builder,
        string connectionName,
        string schemaName,
        IBifrostRelationalRegistrar registrar,
        Action<BifrostBuilder>? configure,
        bool healthCheck)
    {
        var connectionString = builder.Configuration.GetConnectionString(connectionName);
        if (string.IsNullOrEmpty(connectionString))
        {
            throw new InvalidOperationException(
                $"No connection string named '{connectionName}' in configuration. " +
                "In an Aspire AppHost, pass the database resource to the service with WithReference.");
        }

        builder.Services.AddBifrostTelemetry();
        builder.Services.AddBifrost(builder.Configuration, b =>
        {
            b.UseRelational(registrar, connectionString, schemaName);
            b.EnsureSchemaOnStartup();
            b.AddTelemetry();
            if (healthCheck)
            {
                b.AddHealthCheck();
            }

            configure?.Invoke(b);
        });

        return builder;
    }
}