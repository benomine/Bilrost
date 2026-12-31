using Bilrost.Extensions.DependencyInjection;

namespace Bilrost.Data.SqlServer;

/// <summary>
/// Fluent SQL Server registration: <c>x.UseSqlServer(connectionString)</c> plugs the SQL Server
/// provider into <see cref="BilrostBuilder"/> through <c>UseRelational</c>, so the builder assembly
/// never references this module.
/// </summary>
public static class BilrostSqlServerBuilderExtensions
{
    /// <summary>
    /// Registers the SqlServer connection factory, dialect, schema initializer, job repository, and
    /// context serializer for one connection string and schema (default <c>bilrost</c>). Delegates to the
    /// shared relational hook so provider modules stay out of the core dependency graph.
    /// </summary>
    /// <param name="builder">The builder to configure.</param>
    /// <param name="connectionString">SqlServer connection string.</param>
    /// <param name="schemaName">Schema owning the batch tables; defaults to <c>bilrost</c>.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static BilrostBuilder UseSqlServer(
        this BilrostBuilder builder,
        string connectionString,
        string schemaName = "bilrost")
        => builder.UseRelational(new SqlServerRelationalRegistrar(), connectionString, schemaName);
}