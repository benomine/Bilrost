using Bifrost.Extensions.DependencyInjection;

namespace Bifrost.Data.MySql;

/// <summary>
/// Fluent MySQL/MariaDB registration: <c>x.UseMySql(connectionString)</c> plugs the provider into
/// <see cref="BifrostBuilder"/> through <c>UseRelational</c>, so the builder assembly never references
/// this module. Tables are named with the schema prefix convention inside the database the connection
/// string targets, e.g. <c>`bifrost_BATCH_JOB_INSTANCE`</c>.
/// </summary>
public static class BifrostMySqlBuilderExtensions
{
    /// <summary>
    /// Registers the MySQL/MariaDB connection factory, dialect, schema initializer, job repository, and
    /// context serializer for one connection string and table-name prefix (default <c>bifrost</c>).
    /// Delegates to the shared relational hook so provider modules stay out of the core dependency graph.
    /// </summary>
    /// <param name="builder">The builder to configure.</param>
    /// <param name="connectionString">MySQL connection string (e.g. <c>Server=localhost;Port=3306;Database=bifrost;User Id=bifrost;Password=bifrost</c>).</param>
    /// <param name="schemaName">Prefix glued to the batch table names; defaults to <c>bifrost</c>.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static BifrostBuilder UseMySql(
        this BifrostBuilder builder,
        string connectionString,
        string schemaName = "bifrost")
        => builder.UseRelational(new MySqlRelationalRegistrar(), connectionString, schemaName);

    /// <summary>Named alias of <see cref="UseMySql"/> for MariaDB-flavoured configurations; identical behaviour.</summary>
    public static BifrostBuilder UseMariaDb(
        this BifrostBuilder builder,
        string connectionString,
        string schemaName = "bifrost")
        => builder.UseRelational(new MySqlRelationalRegistrar(), connectionString, schemaName);
}