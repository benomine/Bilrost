using Microsoft.Extensions.DependencyInjection;

namespace Bifrost.Data.Sqlite;

/// <summary>
/// SQLite registration hook: wires the <c>Microsoft.Data.Sqlite</c> connection factory (WAL, busy
/// timeout, foreign keys), the SQLite dialect with its counter-table sequences, the schema initializer,
/// the context serializer, and a single job repository that serves both the write-side
/// <see cref="IJobRepository"/> and the read-side <see cref="IJobExplorer"/>. The builder calls
/// <see cref="Register"/> through <c>BifrostBuilder.UseRelational</c>, so this module stays out of the
/// core dependency graph.
/// </summary>
public sealed class SqliteRelationalRegistrar : IBifrostRelationalRegistrar
{
    /// <inheritdoc/>
    public string ProviderName => "sqlite";

    /// <inheritdoc/>
    public void Register(IServiceCollection services, string connectionString, string schemaName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrEmpty(connectionString);
        ArgumentException.ThrowIfNullOrEmpty(schemaName);

        var dialect = new SqliteSqlDialect(schemaName);
        var factory = new SqliteConnectionFactory(connectionString);
        var serializer = JsonExecutionContextSerializer.Default;
        var options = new RelationalJobRepositoryOptions { MaxContextBytes = dialect.MaxContextBytes };

        services.AddSingleton<IConnectionFactory>(factory);
        services.AddSingleton<ISqlDialect>(dialect);
        services.AddSingleton<IExecutionContextSerializer>(serializer);
        services.AddSingleton(options);
        services.AddSingleton<BifrostSchemaInitializer>();

        var repository = new RelationalJobRepository(factory, dialect, serializer, options);
        services.AddSingleton<IJobRepository>(repository);
        services.AddSingleton<IJobExplorer>(repository);
    }
}