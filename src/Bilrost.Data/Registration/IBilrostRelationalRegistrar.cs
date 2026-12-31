using Microsoft.Extensions.DependencyInjection;

namespace Bifrost.Data;

/// <summary>
/// Registration hook implemented by each relational provider module (SqlServer, Postgres, Sqlite).
/// The fluent builder resolves the hook and calls it, so provider modules stay out of the core
/// dependency graph and the builder needs no provider-specific code.
/// </summary>
public interface IBifrostRelationalRegistrar
{
    /// <summary>Provider name used in diagnostics: "sqlserver", "postgres", "sqlite", "mysql".</summary>
    string ProviderName { get; }

    /// <summary>
    /// Registers the connection factory, the dialect, the schema initializer, the job repository,
    /// the job explorer, and the context serializer for one connection string and schema.
    /// </summary>
    void Register(IServiceCollection services, string connectionString, string schemaName);
}