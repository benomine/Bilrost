using Bilrost.Data.Postgres;

using Npgsql;

namespace Bilrost.Extensions.DependencyInjection;

/// <summary>
/// Fluent PostgreSQL Server: <c>x.UsePostgres(connectionString)</c> plugs the PostgreSQL
/// provider into <see cref="BilrostBuilder"/> through <c>UseRelational</c>, so the builder assembly
/// never references this module.
/// </summary>
public static class BilrostPostgresBuilderExtensions
{
    /// <summary>
    /// Registers the PostgreSQL connection factory, dialect, schema initializer, job repository, and
    /// context serializer for one connection string and schema (default <c>bilrost</c>). Delegates to the
    /// shared relational hook so provider modules stay out of the core dependency graph.
    /// </summary>
    /// <param name="builder">The builder to configure.</param>
    /// <param name="connectionString">Npgsql connection string.</param>
    /// <param name="schemaName">Schema owning the batch tables; defaults to <c>bilrost</c>.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static BilrostBuilder UsePostgres(this BilrostBuilder builder, string connectionString, string schemaName = "bilrost")
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(connectionString);
        ArgumentException.ThrowIfNullOrEmpty(schemaName);
        return builder.UseRelational(new PostgresRelationalRegistrar(), connectionString, schemaName);
    }

    /// <summary>
    /// Registers the PostgreSQL provider from an <see cref="NpgsqlDataSource"/> built by the caller,
    /// so the batch tables and the application share one Npgsql pool: the factory opens connections on
    /// that source and <c>GetRequiredService&lt;NpgsqlDataSource&gt;()</c> returns the same instance.
    /// Use this for an Aspire-managed source, a source configured with credentials or instrumentation,
    /// or a fixture pool. The provider disposes the source at shutdown.
    /// </summary>
    /// <param name="builder">The builder to configure.</param>
    /// <param name="dataSource">The Npgsql data source to use for all batch connections.</param>
    /// <param name="schemaName">Schema owning the batch tables; defaults to <c>bilrost</c>.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static BilrostBuilder UsePostgres(this BilrostBuilder builder, NpgsqlDataSource dataSource, string schemaName = "bilrost")
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentException.ThrowIfNullOrEmpty(schemaName);
        return builder.UseRelational(new PostgresRelationalRegistrar(), dataSource, schemaName);
    }

    /// <summary>
    /// Registers the PostgreSQL provider from a <see cref="NpgsqlDataSource"/> resolved when the service
    /// provider is built, for example the Aspire-managed source:
    /// <c>x.UsePostgres(sp =&gt; sp.GetRequiredService&lt;NpgsqlDataSource&gt;())</c>. The batch tables and
    /// the application queries then share one Npgsql pool, with the Aspire instrumentation and health
    /// check already attached. The application registers and owns the source.
    /// </summary>
    /// <param name="builder">The builder to configure.</param>
    /// <param name="dataSourceFactory">Resolves the data source from the built service provider.</param>
    /// <param name="schemaName">Schema owning the batch tables; defaults to <c>bilrost</c>.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static BilrostBuilder UsePostgres(
        this BilrostBuilder builder,
        Func<IServiceProvider, NpgsqlDataSource> dataSourceFactory,
        string schemaName = "bilrost")
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(dataSourceFactory);
        ArgumentException.ThrowIfNullOrEmpty(schemaName);
        return builder.UseRelational(new PostgresRelationalRegistrar(), sp => dataSourceFactory(sp), schemaName);
    }
}