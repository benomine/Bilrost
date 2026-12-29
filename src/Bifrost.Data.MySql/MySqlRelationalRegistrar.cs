using Bifrost;
using Microsoft.Extensions.DependencyInjection;

namespace Bifrost.Data.MySql;

/// <summary>
/// MySQL/MariaDB registration hook: wires the <c>MySqlConnector</c> connection factory, the MySQL
/// dialect with its <c>AUTO_INCREMENT</c> ids and counter-table sequences, the schema initializer, the
/// context serializer, and a single job repository that serves both the write-side
/// <see cref="IJobRepository"/> and the read-side <see cref="IJobExplorer"/>. The builder calls
/// <see cref="Register"/> through <c>BifrostBuilder.UseRelational</c>, so this module stays out of the
/// core dependency graph.
/// </summary>
public sealed class MySqlRelationalRegistrar : IBifrostRelationalRegistrar
{
    /// <inheritdoc/>
    public string ProviderName => "mysql";

    /// <inheritdoc/>
    public void Register(IServiceCollection services, string connectionString, string schemaName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrEmpty(connectionString);
        ArgumentException.ThrowIfNullOrEmpty(schemaName);

        var dialect = new MySqlSqlDialect(schemaName);
        var factory = new MySqlConnectionFactory(connectionString);
        var serializer = JsonExecutionContextSerializer.Default;
        var options = new RelationalJobRepositoryOptions { MaxContextBytes = dialect.MaxContextBytes };

        services.AddSingleton<IConnectionFactory>(factory);
        services.AddSingleton<ISqlDialect>(dialect);
        services.AddSingleton<IExecutionContextSerializer>(serializer);
        services.AddSingleton(options);
        services.AddSingleton<BatchSchemaInitializer>();

        var repository = new RelationalJobRepository(factory, dialect, serializer, options);
        services.AddSingleton<IJobRepository>(repository);
        services.AddSingleton<IJobExplorer>(repository);
    }
}
