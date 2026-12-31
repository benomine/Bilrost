using System.Data.Common;

using Microsoft.Extensions.DependencyInjection;

namespace Bilrost.Data;

/// <summary>
/// Registration hook implemented by each relational provider module (SqlServer, Postgres, Sqlite).
/// The fluent builder resolves the hook and calls it, so provider modules stay out of the core
/// dependency graph and the builder needs no provider-specific code.
/// </summary>
public interface IBilrostRelationalRegistrar
{
    /// <summary>Provider name used in diagnostics: "sqlserver", "postgres", "sqlite", "mysql".</summary>
    string ProviderName { get; }

    /// <summary>
    /// Registers the connection factory, the dialect, the schema initializer, the job repository,
    /// the job explorer, and the context serializer for one connection string and schema.
    /// </summary>
    void Register(IServiceCollection services, string connectionString, string schemaName);

    /// <summary>
    /// Registers the same set from a connection source built by the caller: a pooled
    /// <see cref="DbDataSource"/> (an Aspire-managed <c>NpgsqlDataSource</c>, a
    /// <c>MySqlDataSource</c>, a test fixture). Providers that accept a data source override this;
    /// the default says the provider only takes a connection string.
    /// </summary>
    void Register(IServiceCollection services, DbDataSource dataSource, string schemaName)
        => throw new NotSupportedException(
            $"{ProviderName} registers from a connection string only. Call the connection string overload " +
            "(for example UsePostgres(connectionString, schema)), or register an IConnectionFactory you own.");

    /// <summary>
    /// Registers the same set from a connection source resolved when the provider is built: the
    /// factory pulls the source from the service provider, so a source registered by Aspire,
    /// <c>AddKeyedNpgsqlDataSource</c>, or a module the application already owns serves the batch
    /// tables and the application queries. Providers that accept a data source override this.
    /// </summary>
    void Register(IServiceCollection services, Func<IServiceProvider, DbDataSource> dataSourceFactory, string schemaName)
        => throw new NotSupportedException(
            $"{ProviderName} registers from a connection string only. Call the connection string overload " +
            "(for example UsePostgres(connectionString, schema)).");
}
