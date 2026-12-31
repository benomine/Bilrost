using Bifrost.Data.Postgres;

namespace Bifrost.Extensions.DependencyInjection;

/// <summary>
/// Fluent PostgreSQL Server: <c>x.UsePostgres(connectionString)</c> plugs the PostgreSQL
/// provider into <see cref="BifrostBuilder"/> through <c>UseRelational</c>, so the builder assembly
/// never references this module.
/// </summary>
public static class BifrostPostgresBuilderExtensions
{
    /// <summary>
    /// Registers the PostgreSQL connection factory, dialect, schema initializer, job repository, and
    /// context serializer for one connection string and schema (default <c>bifrost</c>). Delegates to the
    /// shared relational hook so provider modules stay out of the core dependency graph.
    /// </summary>
    /// <param name="builder">The builder to configure.</param>
    /// <param name="connectionString">Npgsql connection string.</param>
    /// <param name="schemaName">Schema owning the batch tables; defaults to <c>bifrost</c>.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static BifrostBuilder UsePostgres(this BifrostBuilder builder, string connectionString, string schemaName = "bifrost")
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(connectionString);
        ArgumentException.ThrowIfNullOrEmpty(schemaName);
        return builder.UseRelational(new PostgresRelationalRegistrar(), connectionString, schemaName);
    }
}