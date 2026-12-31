using System.Data.Common;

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
    /// Also registers the recommended <see cref="NpgsqlDataSource"/>.
    /// </summary>
    public void Register(IServiceCollection services, string connectionString, string schemaName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrEmpty(connectionString);
        ArgumentException.ThrowIfNullOrEmpty(schemaName);

        RegisterCore(services, new PostgresConnectionFactory(connectionString), schemaName);
        services.AddNpgsqlDataSource(connectionString);
    }

    /// <summary>
    /// Registers the same set from an <see cref="NpgsqlDataSource"/> built by the caller: the batch
    /// tables and the application queries share that one pool, and the injected
    /// <see cref="NpgsqlDataSource"/> is the instance passed in. The provider disposes it at shutdown,
    /// so do not dispose it yourself while the host is running.
    /// </summary>
    public void Register(IServiceCollection services, DbDataSource dataSource, string schemaName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentException.ThrowIfNullOrEmpty(schemaName);

        NpgsqlDataSource postgres = RequireNpgsql(dataSource);
        RegisterCore(services, new PostgresConnectionFactory(postgres), schemaName);
        services.AddSingleton<NpgsqlDataSource>(postgres);
        services.AddSingleton<DbDataSource>(postgres);
    }

    private static void RegisterCore(IServiceCollection services, IConnectionFactory factory, string schemaName)
    {
        var dialect = new PostgresSqlDialect(schemaName);
        var serializer = JsonExecutionContextSerializer.Default;
        var options = new RelationalJobRepositoryOptions { MaxContextBytes = dialect.MaxContextBytes };

        services.AddSingleton<IConnectionFactory>(factory);
        services.AddSingleton<ISqlDialect>(dialect);
        services.AddSingleton<IExecutionContextSerializer>(serializer);
        services.AddSingleton(options);
        services.AddSingleton<BilrostSchemaInitializer>();

        var repository = new RelationalJobRepository(factory, dialect, serializer, options);
        services.AddSingleton<IJobRepository>(repository);
        services.AddSingleton<IJobExplorer>(repository);
    }

    /// <summary>
    /// Registers the same set from a source resolved when the provider is built: the connection factory
    /// pulls the <see cref="NpgsqlDataSource"/> from the service provider, so an Aspire-managed source,
    /// a keyed source, or a fixture pool serves the batch tables and the application queries. The source
    /// is not registered here: the application keeps registering it as it likes, and owns its lifetime.
    /// </summary>
    public void Register(
        IServiceCollection services,
        Func<IServiceProvider, DbDataSource> dataSourceFactory,
        string schemaName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(dataSourceFactory);
        ArgumentException.ThrowIfNullOrEmpty(schemaName);

        var dialect = new PostgresSqlDialect(schemaName);
        var serializer = JsonExecutionContextSerializer.Default;
        var options = new RelationalJobRepositoryOptions { MaxContextBytes = dialect.MaxContextBytes };

        services.AddSingleton<IConnectionFactory>(sp => new PostgresConnectionFactory(RequireNpgsql(dataSourceFactory(sp))));
        services.AddSingleton<ISqlDialect>(dialect);
        services.AddSingleton<IExecutionContextSerializer>(serializer);
        services.AddSingleton(options);
        services.AddSingleton<BilrostSchemaInitializer>();
        services.AddSingleton<RelationalJobRepository>(sp =>
            new RelationalJobRepository(sp.GetRequiredService<IConnectionFactory>(), dialect, serializer, options));
        services.AddSingleton<IJobRepository>(sp => sp.GetRequiredService<RelationalJobRepository>());
        services.AddSingleton<IJobExplorer>(sp => sp.GetRequiredService<RelationalJobRepository>());
    }

    private NpgsqlDataSource RequireNpgsql(DbDataSource dataSource)
    {
        if (dataSource is not NpgsqlDataSource postgres)
        {
            throw new ArgumentException(
                $"{ProviderName} needs an NpgsqlDataSource, got {dataSource.GetType().Name}.",
                nameof(dataSource));
        }

        return postgres;
    }
}
