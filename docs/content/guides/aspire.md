# .NET Aspire

Bilrost provides Aspire integrations for both the service project and the AppHost. The service-side
integration can resolve a named connection string and wire schema initialization, telemetry, and a
health check.

## Configure a service

Use the integration matching the database resource configured by the AppHost:

```csharp
builder.AddBilrostPostgres(
    "bilrost",
    configure: options => options
        .AddJob<ImportJob>()
        .UseChunkSize(1000));

builder.AddOpenTelemetry()
    .WithBilrostTelemetry();
```

Service registration helpers are also available for SQL Server, MySQL, MariaDB, and SQLite. A
connection-string-by-name extension can be used when configuring the regular DI builder:

```csharp
builder.Services.AddBilrost(
    builder.Configuration,
    options => options
        .UsePostgresByConnection("bilrost")
        .AddJob<ImportJob>());
```

## Add AppHost resources

The AppHost integration provides Bilrost-oriented resources and a helper to reference the selected
database from a project:

```csharp
var postgres = builder.AddBilrostPostgres("postgres");
var sqlServer = builder.AddBilrostSqlServer("sqlserver");
var mariaDb = builder.AddBilrostMariaDb("mariadb");
var sqlite = builder.AddBilrostSqlite("sqlite");

builder.AddProject<Projects.Importer>("importer")
    .WithBilrostReference(postgres, "bilrost");
```

The SQLite resource supplies a connection string that points to a file; it does not start a database
container. PostgreSQL, SQL Server, and MariaDB resources follow their corresponding Aspire resource
requirements.

Use the same connection-string name in `WithBilrostReference` and the service configuration. See the
repository's Aspire sample for an end-to-end AppHost/service layout.
