using Bilrost.Extensions.DependencyInjection;

using MySqlConnector;

namespace Bilrost.Data.MySql;

/// <summary>
/// Fluent MySQL/MariaDB registration: <c>x.UseMySql(connectionString)</c> plugs the provider into
/// <see cref="BilrostBuilder"/> through <c>UseRelational</c>, so the builder assembly never references
/// this module. Tables are named with the schema prefix convention inside the database the connection
/// string targets, e.g. <c>`bilrost_BATCH_JOB_INSTANCE`</c>.
/// </summary>
public static class BilrostMySqlBuilderExtensions
{
    /// <summary>
    /// Registers the MySQL/MariaDB connection factory, dialect, schema initializer, job repository, and
    /// context serializer for one connection string and table-name prefix (default <c>bilrost</c>).
    /// Delegates to the shared relational hook so provider modules stay out of the core dependency graph.
    /// </summary>
    /// <param name="builder">The builder to configure.</param>
    /// <param name="connectionString">MySQL connection string (e.g. <c>Server=localhost;Port=3306;Database=bilrost;User Id=bilrost;Password=bilrost</c>).</param>
    /// <param name="schemaName">Prefix glued to the batch table names; defaults to <c>bilrost</c>.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static BilrostBuilder UseMySql(
        this BilrostBuilder builder,
        string connectionString,
        string schemaName = "bilrost")
        => builder.UseRelational(new MySqlRelationalRegistrar(), connectionString, schemaName);

    /// <summary>Named alias of <see cref="UseMySql(BilrostBuilder, string, string)"/> for MariaDB-flavoured configurations; identical behaviour.</summary>
    public static BilrostBuilder UseMariaDb(
        this BilrostBuilder builder,
        string connectionString,
        string schemaName = "bilrost")
        => builder.UseRelational(new MySqlRelationalRegistrar(), connectionString, schemaName);

    /// <summary>
    /// Registers the MySQL/MariaDB provider from a <see cref="MySqlDataSource"/> built by the caller,
    /// so the batch tables and the application share one MySqlConnector pool: the factory opens
    /// connections on that source and <c>GetRequiredService&lt;MySqlDataSource&gt;()</c> returns the same
    /// instance. Use this for a source configured with credentials, pooling, tracing, or a fixture pool.
    /// The provider disposes the source at shutdown.
    /// </summary>
    /// <param name="builder">The builder to configure.</param>
    /// <param name="dataSource">The MySqlConnector data source to use for all batch connections.</param>
    /// <param name="schemaName">Prefix glued to the batch table names; defaults to <c>bilrost</c>.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static BilrostBuilder UseMySql(
        this BilrostBuilder builder,
        MySqlDataSource dataSource,
        string schemaName = "bilrost")
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentException.ThrowIfNullOrEmpty(schemaName);
        return builder.UseRelational(new MySqlRelationalRegistrar(), dataSource, schemaName);
    }

    /// <summary>
    /// Registers the MySQL/MariaDB provider from a <see cref="MySqlDataSource"/> resolved when the
    /// service provider is built, for example a source registered by the application:
    /// <c>x.UseMySql(sp =&gt; sp.GetRequiredService&lt;MySqlDataSource&gt;())</c>. The batch tables and
    /// the application queries then share one pool. The application registers and owns the source.
    /// </summary>
    /// <param name="builder">The builder to configure.</param>
    /// <param name="dataSourceFactory">Resolves the data source from the built service provider.</param>
    /// <param name="schemaName">Prefix glued to the batch table names; defaults to <c>bilrost</c>.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static BilrostBuilder UseMySql(
        this BilrostBuilder builder,
        Func<IServiceProvider, MySqlDataSource> dataSourceFactory,
        string schemaName = "bilrost")
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(dataSourceFactory);
        ArgumentException.ThrowIfNullOrEmpty(schemaName);
        return builder.UseRelational(new MySqlRelationalRegistrar(), sp => dataSourceFactory(sp), schemaName);
    }

    /// <summary>Named alias of <see cref="UseMySql(BilrostBuilder, MySqlDataSource, string)"/> for
    /// MariaDB-flavoured configurations; identical behaviour.</summary>
    public static BilrostBuilder UseMariaDb(
        this BilrostBuilder builder,
        MySqlDataSource dataSource,
        string schemaName = "bilrost")
        => builder.UseMySql(dataSource, schemaName);

    /// <summary>Named alias of <see cref="UseMySql(BilrostBuilder, Func{IServiceProvider, MySqlDataSource}, string)"/>
    /// for MariaDB-flavoured configurations; identical behaviour.</summary>
    public static BilrostBuilder UseMariaDb(
        this BilrostBuilder builder,
        Func<IServiceProvider, MySqlDataSource> dataSourceFactory,
        string schemaName = "bilrost")
        => builder.UseMySql(sp => dataSourceFactory(sp), schemaName);
}