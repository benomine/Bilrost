using Bilrost.Extensions.DependencyInjection;

namespace Bilrost.Data.MariaDb;

/// <summary>
/// Fluent MariaDB registration: <c>x.UseMariaDb(connectionString)</c> plugs the provider into
/// <see cref="BilrostBuilder"/> through <c>UseRelational</c>, so the builder assembly never references
/// this module. Tables are named with the schema prefix convention inside the database the connection
/// string targets, e.g. <c>`bilrost_BATCH_JOB_INSTANCE`</c>.
/// </summary>
public static class BilrostMariaDbBuilderExtensions
{
    /// <summary>
    /// Registers the MariaDB connection factory, dialect, schema initializer, job repository, and
    /// context serializer for one connection string and table-name prefix (default <c>bilrost</c>).
    /// Delegates to the shared relational hook so provider modules stay out of the core dependency graph.
    /// </summary>
    /// <param name="builder">The builder to configure.</param>
    /// <param name="connectionString">MariaDb connection string (e.g. <c>Server=localhost;Port=3306;Database=bilrost;User Id=bilrost;Password=bilrost</c>).</param>
    /// <param name="schemaName">Prefix glued to the batch table names; defaults to <c>bilrost</c>.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static BilrostBuilder UseMariaDb(
        this BilrostBuilder builder,
        string connectionString,
        string schemaName = "bilrost")
        => builder.UseRelational(new MariaDbRelationalRegistrar(), connectionString, schemaName);
}