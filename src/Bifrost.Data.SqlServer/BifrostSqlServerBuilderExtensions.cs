using Bifrost.Extensions.DependencyInjection;

namespace Bifrost.Data.SqlServer;

/// <summary>
/// Fluent SQL Server registration: <c>x.UseSqlServer(connectionString)</c> plugs the SQL Server
/// provider into <see cref="BifrostBuilder"/> through <c>UseRelational</c>, so the builder assembly
/// never references this module.
/// </summary>
public static class BifrostSqlServerBuilderExtensions
{
    /// <summary>
    /// Registers the SqlServer connection factory, dialect, schema initializer, job repository, and
    /// context serializer for one connection string and schema (default <c>bifrost</c>). Delegates to the
    /// shared relational hook so provider modules stay out of the core dependency graph.
    /// </summary>
    /// <param name="builder">The builder to configure.</param>
    /// <param name="connectionString">SqlServer connection string.</param>
    /// <param name="schemaName">Schema owning the batch tables; defaults to <c>bifrost</c>.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static BifrostBuilder UseSqlServer(
        this BifrostBuilder builder,
        string connectionString,
        string schemaName = "bifrost")
        => builder.UseRelational(new SqlServerRelationalRegistrar(), connectionString, schemaName);
}