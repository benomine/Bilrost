# .NET Aspire

Bifrost provides Aspire integrations for both the service project and the AppHost. The service-side
integration can resolve a named connection string and wire schema initialization, telemetry, and a
health check.

## Configure a service

Use the integration matching the database resource configured by the AppHost:

```csharp
builder.AddBifrostPostgres(
    "bifrost",
    configure: options => options
        .AddJob<ImportJob>()
        .UseChunkSize(1000));

builder.Services.AddOpenTelemetry()
    .WithBifrostTelemetry();
```

Service registration helpers are also available for SQL Server, MySQL, MariaDB, and SQLite. A
connection-string-by-name extension can be used when configuring the regular DI builder:

```csharp
builder.Services.AddBifrost(
    builder.Configuration,
    options => options
        .UsePostgresByConnection("bifrost")
        .AddJob<ImportJob>());
```

## Add AppHost resources

The AppHost integration provides Bifrost-oriented resources and a helper to reference the selected
database from a project:

```csharp
var postgres = builder.AddBifrostPostgres("postgres");
var sqlServer = builder.AddBifrostSqlServer("sqlserver");
var mariaDb = builder.AddBifrostMariaDb("mariadb");
var sqlite = builder.AddBifrostSqlite("sqlite");

builder.AddProject<Projects.Importer>("importer")
    .WithBifrostReference(postgres, "bifrost");
```

The SQLite resource supplies a connection string that points to a file; it does not start a database
container. PostgreSQL, SQL Server, and MariaDB resources follow their corresponding Aspire resource
requirements.

Use the same connection-string name in `WithBifrostReference` and the service configuration. See the
repository's Aspire sample for an end-to-end AppHost/service layout.
