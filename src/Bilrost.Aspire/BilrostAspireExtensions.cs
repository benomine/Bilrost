using Aspire.Microsoft.Data.SqlClient;
using Aspire.Npgsql;

using Bilrost.Data;
using Bilrost.Data.MySql;
using Bilrost.Data.Postgres;
using Bilrost.Data.Sqlite;
using Bilrost.Data.SqlServer;
using Bilrost.Extensions.DependencyInjection;
using Bilrost.Telemetry;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Npgsql;

namespace Bilrost.Aspire;

/// <summary>
/// One-call Aspire registration for a Bilrost service. Each method wires the Aspire client
/// component for the provider when one exists (OpenTelemetry tracing and the provider health
/// check), then registers the matching Bilrost relational provider, the startup schema
/// initialisation, Bilrost telemetry, the job-store health check, and the jobs.
/// <code>
/// builder.AddBilrostPostgres("bilrost", configure: x =&gt; x.UseChunkSize(1000).AddJobWorker&lt;ImportJob&gt;());
/// </code>
/// </summary>
public static class BilrostAspireExtensions
{
    /// <summary>PostgreSQL: Aspire <c>AddNpgsqlDataSource</c> + Bilrost relational registration.
    /// The Aspire-managed <see cref="NpgsqlDataSource"/> is the one the batch tables use, so the pool,
    /// the OpenTelemetry instrumentation and the health check are shared by the batch and the app.</summary>
    public static IHostApplicationBuilder AddBilrostPostgres(
        this IHostApplicationBuilder builder,
        string connectionName,
        string schemaName = "bilrost",
        Action<BilrostBuilder>? configure = null,
        Action<NpgsqlSettings>? configureSettings = null,
        bool healthCheck = true)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddNpgsqlDataSource(connectionName, configureSettings);
        return AddCore(
            builder,
            b => b.UsePostgres(
                sp => sp.GetKeyedService<NpgsqlDataSource>(connectionName) ?? sp.GetRequiredService<NpgsqlDataSource>(),
                schemaName),
            configure,
            healthCheck);
    }

    /// <summary>SQL Server: Aspire <c>AddSqlServerClient</c> + Bilrost relational registration.</summary>
    public static IHostApplicationBuilder AddBilrostSqlServer(
        this IHostApplicationBuilder builder,
        string connectionName,
        string schemaName = "bilrost",
        Action<BilrostBuilder>? configure = null,
        Action<MicrosoftDataSqlClientSettings>? configureSettings = null,
        bool healthCheck = true)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddSqlServerClient(connectionName, configureSettings);
        return AddCore(builder, connectionName, schemaName, new SqlServerRelationalRegistrar(), configure, healthCheck);
    }

    /// <summary>MySQL / MariaDB: Bilrost relational registration (no Aspire client component exists).</summary>
    public static IHostApplicationBuilder AddBilrostMySql(
        this IHostApplicationBuilder builder,
        string connectionName,
        string schemaName = "bilrost",
        Action<BilrostBuilder>? configure = null,
        bool healthCheck = true)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return AddCore(builder, connectionName, schemaName, new MySqlRelationalRegistrar(), configure, healthCheck);
    }

    /// <summary>MariaDB flavour of <see cref="AddBilrostMySql"/>.</summary>
    public static IHostApplicationBuilder AddBilrostMariaDb(
        this IHostApplicationBuilder builder,
        string connectionName,
        string schemaName = "bilrost",
        Action<BilrostBuilder>? configure = null,
        bool healthCheck = true)
        => builder.AddBilrostMySql(connectionName, schemaName, configure, healthCheck);

    /// <summary>SQLite: Bilrost relational registration (no Aspire client component exists).</summary>
    public static IHostApplicationBuilder AddBilrostSqlite(
        this IHostApplicationBuilder builder,
        string connectionName,
        string schemaName = "bilrost",
        Action<BilrostBuilder>? configure = null,
        bool healthCheck = true)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return AddCore(builder, connectionName, schemaName, new SqliteRelationalRegistrar(), configure, healthCheck);
    }

    /// <summary>In-memory registration: no database, no schema, telemetry and jobs only.</summary>
    public static IHostApplicationBuilder AddBilrostInMemory(
        this IHostApplicationBuilder builder,
        Action<BilrostBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddBilrostTelemetry();
        builder.Services.AddBilrost(builder.Configuration, b =>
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
        IBilrostRelationalRegistrar registrar,
        Action<BilrostBuilder>? configure,
        bool healthCheck)
    {
        var connectionString = builder.Configuration.GetConnectionString(connectionName);
        if (string.IsNullOrEmpty(connectionString))
        {
            throw new InvalidOperationException(
                $"No connection string named '{connectionName}' in configuration. " +
                "In an Aspire AppHost, pass the database resource to the service with WithReference.");
        }

        return AddCore(builder, b => b.UseRelational(registrar, connectionString, schemaName), configure, healthCheck);
    }

    private static IHostApplicationBuilder AddCore(
        IHostApplicationBuilder builder,
        Action<BilrostBuilder> register,
        Action<BilrostBuilder>? configure,
        bool healthCheck)
    {
        builder.Services.AddBilrostTelemetry();
        builder.Services.AddBilrost(builder.Configuration, b =>
        {
            register(b);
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