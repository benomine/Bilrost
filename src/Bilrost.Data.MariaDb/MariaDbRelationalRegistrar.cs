using System.Data.Common;

using Microsoft.Extensions.DependencyInjection;

using MySqlConnector;

namespace Bilrost.Data.MariaDb;

/// <summary>
/// MySQL/MariaDB registration hook: wires the <c>MySqlConnector</c> connection factory, the MySQL
/// dialect with its <c>AUTO_INCREMENT</c> ids and counter-table sequences, the schema initializer, the
/// context serializer, and a single job repository that serves both the write-side
/// <see cref="IJobRepository"/> and the read-side <see cref="IJobExplorer"/>. The builder calls
/// <see cref="Register(IServiceCollection, string, string)"/> through <c>BilrostBuilder.UseRelational</c>,
/// so this module stays out of the
/// core dependency graph.
/// </summary>
public sealed class MariaDbRelationalRegistrar : IBilrostRelationalRegistrar
{
    /// <inheritdoc/>
    public string ProviderName => "mysql";

    /// <summary>
    /// Registers the connection factory, the dialect, the schema initializer, the job repository,
    /// the job explorer, and the context serializer for one connection string and schema.
    /// Also registers the recommended <see cref="MySqlDataSource"/>.
    /// </summary>
    public void Register(IServiceCollection services, string connectionString, string schemaName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrEmpty(connectionString);
        ArgumentException.ThrowIfNullOrEmpty(schemaName);

        RegisterCore(services, new MariaDbConnectionFactory(connectionString), schemaName);
        services.AddMySqlDataSource(connectionString);
    }

    /// <summary>
    /// Registers the same set from a <see cref="MySqlDataSource"/> built by the caller: the batch
    /// tables and the application queries share that one pool, and the injected
    /// <see cref="MySqlDataSource"/> is the instance passed in. The provider disposes it at shutdown,
    /// so do not dispose it yourself while the host is running.
    /// </summary>
    public void Register(IServiceCollection services, DbDataSource dataSource, string schemaName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentException.ThrowIfNullOrEmpty(schemaName);

        MySqlDataSource mysql = RequireMySql(dataSource);
        RegisterCore(services, new MariaDbConnectionFactory(mysql), schemaName);
        services.AddSingleton<MySqlDataSource>(mysql);
        services.AddSingleton<DbDataSource>(mysql);
    }

    /// <summary>
    /// Registers the same set from a source resolved when the provider is built: the connection factory
    /// pulls the <see cref="MySqlDataSource"/> from the service provider, so a source registered by the
    /// application, a keyed source, or a fixture pool serves the batch tables and the application
    /// queries. The source is not registered here: the application keeps registering it as it likes, and
    /// owns its lifetime.
    /// </summary>
    public void Register(
        IServiceCollection services,
        Func<IServiceProvider, DbDataSource> dataSourceFactory,
        string schemaName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(dataSourceFactory);
        ArgumentException.ThrowIfNullOrEmpty(schemaName);

        var dialect = new MariaDbSqlDialect(schemaName);
        var serializer = JsonExecutionContextSerializer.Default;
        var options = new RelationalJobRepositoryOptions { MaxContextBytes = dialect.MaxContextBytes };

        services.AddSingleton<IConnectionFactory>(sp => new MariaDbConnectionFactory(RequireMySql(dataSourceFactory(sp))));
        services.AddSingleton<ISqlDialect>(dialect);
        services.AddSingleton<IExecutionContextSerializer>(serializer);
        services.AddSingleton(options);
        services.AddSingleton<BilrostSchemaInitializer>();
        services.AddSingleton<RelationalJobRepository>(sp =>
            new RelationalJobRepository(sp.GetRequiredService<IConnectionFactory>(), dialect, serializer, options));
        services.AddSingleton<IJobRepository>(sp => sp.GetRequiredService<RelationalJobRepository>());
        services.AddSingleton<IJobExplorer>(sp => sp.GetRequiredService<RelationalJobRepository>());
    }

    private static void RegisterCore(IServiceCollection services, IConnectionFactory factory, string schemaName)
    {
        var dialect = new MariaDbSqlDialect(schemaName);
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

    private MySqlDataSource RequireMySql(DbDataSource dataSource)
    {
        if (dataSource is not MySqlDataSource mysql)
        {
            throw new ArgumentException(
                $"{ProviderName} needs a MySqlDataSource, got {dataSource.GetType().Name}.",
                nameof(dataSource));
        }

        return mysql;
    }
}
