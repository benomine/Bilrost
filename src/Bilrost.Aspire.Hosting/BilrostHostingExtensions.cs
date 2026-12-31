namespace Bilrost.Aspire.Hosting;

/// <summary>
/// AppHost extensions that create the database Bilrost expects: a server plus one
/// <c>bilrost</c> database, named so the connection string lands in the
/// <c>ConnectionStrings</c> section the service reads, ready for
/// <c>AddBilrostPostgres("bilrost")</c> and friends in the service project.
/// <code>
/// var db = builder.AddBilrostPostgres("postgres");
/// builder.AddProject&lt;ImportService&gt;("import").WithBilrostReference(db, "bilrost");
/// </code>
/// </summary>
public static class BilrostHostingExtensions
{
    /// <summary>The default database name Bilrost services connect to.</summary>
    public const string DefaultDatabaseName = "bilrost";

    /// <summary>Adds a PostgreSQL server with a Bilrost database.</summary>
    public static IResourceBuilder<PostgresDatabaseResource> AddBilrostPostgres(
        this IDistributedApplicationBuilder builder,
        string name,
        string databaseName = DefaultDatabaseName,
        IResourceBuilder<ParameterResource>? userName = null,
        IResourceBuilder<ParameterResource>? password = null,
        int? port = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var server = builder.AddPostgres(name, userName, password, port);
        return server.AddDatabase(databaseName);
    }

    /// <summary>Adds a SQL Server instance with a Bilrost database.</summary>
    public static IResourceBuilder<SqlServerDatabaseResource> AddBilrostSqlServer(
        this IDistributedApplicationBuilder builder,
        string name,
        string databaseName = DefaultDatabaseName,
        IResourceBuilder<ParameterResource>? password = null,
        int? port = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var server = builder.AddSqlServer(name, password, port);
        return server.AddDatabase(databaseName);
    }

    /// <summary>Adds a MySQL server with a Bilrost database.</summary>
    public static IResourceBuilder<MySqlDatabaseResource> AddBilrostMySql(
        this IDistributedApplicationBuilder builder,
        string name,
        string databaseName = DefaultDatabaseName,
        IResourceBuilder<ParameterResource>? password = null,
        int? port = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var server = builder.AddMySql(name, password, port);
        return server.AddDatabase(databaseName);
    }

    /// <summary>Adds a MariaDB server (MySQL image swapped for <c>mariadb</c>) with a Bilrost database.</summary>
    public static IResourceBuilder<MySqlDatabaseResource> AddBilrostMariaDb(
        this IDistributedApplicationBuilder builder,
        string name,
        string databaseName = DefaultDatabaseName,
        IResourceBuilder<ParameterResource>? password = null,
        int? port = null,
        string imageTag = "11.4")
    {
        ArgumentNullException.ThrowIfNull(builder);
        var server = builder.AddMySql(name, password, port).WithImage("mariadb", imageTag);
        return server.AddDatabase(databaseName);
    }

    /// <summary>
    /// Adds a SQLite file resource: the directory is created under the AppHost directory, and the
    /// connection string is the file path, so a service sharing the machine opens the same file.
    /// </summary>
    public static IResourceBuilder<BilrostSqliteResource> AddBilrostSqlite(
        this IDistributedApplicationBuilder builder,
        string name,
        string? databaseFileName = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(name);
        var directory = Path.Combine(builder.AppHostDirectory, "bilrost-data");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, databaseFileName ?? $"{name}.db");
        return builder.AddResource(new BilrostSqliteResource(name, path));
    }

    /// <summary>Injects a Bilrost connection string into a project under the given connection name.</summary>
    public static IResourceBuilder<TProject> WithBilrostReference<TProject>(
        this IResourceBuilder<TProject> project,
        IResourceBuilder<IResourceWithConnectionString> resource,
        string connectionName)
        where TProject : IResourceWithEnvironment
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(resource);
        ArgumentException.ThrowIfNullOrEmpty(connectionName);
        return project.WithReference(resource, connectionName, optional: false);
    }
}