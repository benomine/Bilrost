using Bifrost.Extensions.DependencyInjection;

namespace Bifrost.Data.Sqlite;

/// <summary>
/// Fluent SQLite registration: <c>x.UseSqlite(connectionString)</c> plugs the SQLite provider into
/// <see cref="BifrostBuilder"/> through <c>UseRelational</c>, so the builder assembly never references
/// this module. Tables are named with the schema prefix convention, e.g.
/// <c>"bifrost_BATCH_JOB_INSTANCE"</c>.
/// </summary>
public static class BifrostSqliteBuilderExtensions
{
    /// <summary>
    /// Registers the SQLite connection factory (WAL, busy timeout, foreign keys), dialect, schema
    /// initializer, job repository, and context serializer for one connection string and schema prefix
    /// (default <c>bifrost</c>). Delegates to the shared relational hook so provider modules stay out of
    /// the core dependency graph.
    /// </summary>
    /// <param name="builder">The builder to configure.</param>
    /// <param name="connectionString">SQLite connection string (e.g. <c>Data Source=batch.db</c>).</param>
    /// <param name="schemaName">Prefix glued to the batch table names; defaults to <c>bifrost</c>.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static BifrostBuilder UseSqlite(
        this BifrostBuilder builder,
        string connectionString,
        string schemaName = "bifrost")
        => builder.UseRelational(new SqliteRelationalRegistrar(), connectionString, schemaName);
}