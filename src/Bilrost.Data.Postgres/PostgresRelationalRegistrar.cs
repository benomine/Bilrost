using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace Bilrost.Data.Postgres;

/// <summary>
/// PostgreSQL registration hook: wires the Npgsql connection factory, the Postgres dialect, the
/// schema initializer, the context serializer, and a single job repository that serves both the
/// write-side <see cref="IJobRepository"/> and the read-side <see cref="IJobExplorer"/>.
/// </summary>
public sealed class PostgresRelationalRegistrar : IBilrostRelationalRegistrar
{
    /// <inheritdoc/>
    public string ProviderName => "postgres";

    /// <summary>
    /// Registers the connection factory, the dialect, the schema initializer, the job repository,
    /// the job explorer, and the context serializer for one connection string and schema.
    /// Also register the recommended <see cref="NpgsqlDataSource"/>.
    /// </summary>
    public void Register(IServiceCollection services, string connectionString, string schemaName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrEmpty(connectionString);
        ArgumentException.ThrowIfNullOrEmpty(schemaName);

        var dialect = new PostgresSqlDialect(schemaName);
        var factory = new PostgresConnectionFactory(connectionString);
        var serializer = JsonExecutionContextSerializer.Default;
        var options = new RelationalJobRepositoryOptions { MaxContextBytes = dialect.MaxContextBytes };

        services.AddSingleton<IConnectionFactory>(factory);
        services.AddSingleton<ISqlDialect>(dialect);
        services.AddSingleton<IExecutionContextSerializer>(serializer);
        services.AddSingleton(options);
        services.AddSingleton<BilrostSchemaInitializer>();
        services.AddNpgsqlDataSource(connectionString);

        var repository = new RelationalJobRepository(factory, dialect, serializer, options);
        services.AddSingleton<IJobRepository>(repository);
        services.AddSingleton<IJobExplorer>(repository);
    }
}