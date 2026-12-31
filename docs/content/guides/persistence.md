# Relational persistence

Bilrost's relational repository stores job instances, job executions, parameters, execution contexts,
step executions, and step contexts. The schema follows the `BATCH_*` table naming convention and is
created by the provider's schema initializer.

## Configure a provider

Select one provider package and configure it through the Bilrost builder:

```csharp
builder.Services.AddBilrost(x => x
    .UseSqlServer(connectionString, schemaName: "bilrost")
    .EnsureSchemaOnStartup()
    .AddJob<ImportJob>());
```

`EnsureSchemaOnStartup()` asks Bilrost to create the metadata schema during host startup. In
production, ensure the application's database identity has the permissions required by your chosen
schema-management strategy.

The schema name is `bilrost` by default. SQL Server and PostgreSQL use a database schema; MySQL,
MariaDB, and SQLite use a table-name prefix. See
[providers](../reference/packages.md#database-providers) for details.

If deployments create database objects through migrations instead of Bilrost's startup initializer,
use the complete provider-specific DDL in
[Manual schema migrations](./manual-schema-migrations.md).

PostgreSQL, MySQL, and MariaDB accept a data source; their shapes are listed below. SQL Server and
SQLite register from a connection string, and their pooling is governed by the connection string
options of their driver.

## Registering PostgreSQL

PostgreSQL has six registration shapes. All of them wire the same set: connection factory, dialect,
schema initializer, `IJobRepository`, `IJobExplorer`, and the context serializer. Pick the one that
matches how your host already manages its connection.

### Connection string

The direct form. Bilrost builds the `NpgsqlDataSource` from the string and registers it for injection.

```csharp
builder.Services.AddBilrost(x => x
    .UsePostgres("Host=db;Database=batch;Username=batch;Password=batch", schemaName: "bilrost")
    .EnsureSchemaOnStartup()
    .AddJob<ImportJob>());
```

### Connection string from configuration

`AddBilrost` with the `IConfiguration` overload lets the builder read the named connection string. The
Aspire package adds `UsePostgresByConnection` for the same shape on a plain host:

```csharp
builder.Services.AddBilrost(builder.Configuration, x => x
    .UsePostgresByConnection("bilrost", schemaName: "bilrost")
    .AddJob<ImportJob>());

// Or read the string yourself and pass it.
string connectionString = x.GetBatchConnectionString("bilrost");
x.UsePostgres(connectionString, "bilrost");
```

`GetBatchConnectionString` throws when the name is missing from configuration, so a misnamed connection
fails at startup instead of at the first chunk.

### NpgsqlDataSource you built

Use this when the pool needs your credentials, your instrumentation, your timeouts. The batch tables and
your application queries share that one pool, and `GetRequiredService<NpgsqlDataSource>()` returns the
same instance the batch uses. The provider disposes the source at shutdown, so do not dispose it yourself
while the host is running.

```csharp
var dataSource = new NpgsqlDataSourceBuilder(connectionString)
    .WithMetrics()
    .Build();

builder.Services.AddBilrost(x => x
    .UsePostgres(dataSource, schemaName: "bilrost")
    .EnsureSchemaOnStartup()
    .AddJob<ImportJob>());
```

### NpgsqlDataSource resolved at build time

Use this when someone else registers the source: Aspire, `AddKeyedNpgsqlDataSource`, a module your
application already owns, a test fixture. The factory runs when the service provider is built, so the
batch pulls the source that is already there, with its instrumentation and health check attached. Bilrost
does not register the source in this shape; the application keeps registering it as it likes, and owns
its lifetime.

```csharp
builder.Services.AddBilrost(x => x
    .UsePostgres(sp => sp.GetRequiredService<NpgsqlDataSource>(), schemaName: "bilrost"));

// Keyed source.
builder.Services.AddBilrost(x => x
    .UsePostgres(sp => sp.GetRequiredKeyedService<NpgsqlDataSource>("batch"), "bilrost"));
```

### Generic registrar

`UseRegistrar` and `UseRelational` take the provider hook directly, which is the API the fluent provider
extensions delegate to. Use them to add a provider of your own, or to keep the builder free of the
provider package in a shared composition root. All three source shapes are accepted.

```csharp
builder.Services.AddBilrost(x => x
    .UseRegistrar<PostgresRelationalRegistrar>(connectionString, "bilrost"));

x.UseRelational(new PostgresRelationalRegistrar(), dataSource, "bilrost");
x.UseRelational(new PostgresRelationalRegistrar(), sp => sp.GetRequiredService<NpgsqlDataSource>(), "bilrost");
```

`PostgresRelationalRegistrar.ProviderName` is `"postgres"`. The data source overloads on
`IBilrostRelationalRegistrar` are default interface members that say the provider registers from a
connection string only, so a provider that does not accept a data source fails with a message naming the
provider. PostgreSQL, MySQL, and MariaDB implement the data source path; SQL Server and SQLite do not.

### Aspire

One call on `IHostApplicationBuilder` wires the Aspire Npgsql component, the relational registration,
the startup schema, telemetry, and the health check. The connection name is exactly what an AppHost
injects through `WithReference`, and the Aspire-managed source is the one the batch uses, so the
instrumentation and the health check cover the batch connections as well.

```csharp
builder.AddBilrostPostgres("bilrost", configure: x => x.UseChunkSize(1000).AddJob<ImportJob>());

// Schema, settings and health check are explicit when you need them.
builder.AddBilrostPostgres(
    "bilrost",
    schemaName: "batch",
    configure: x => x.AddJobWorker<ImportJob>(),
    configureSettings: settings => settings.DisableHealthChecks = true,
    healthCheck: true);
```

See [Aspire](./aspire.md) for the AppHost side.

### Summary

| Shape | Who owns the pool | When it applies |
|---|---|---|
| `UsePostgres(connectionString, schema)` | Bilrost | Simple hosts, one connection string |
| `UsePostgresByConnection(name, schema)` | Bilrost | Named connection string in configuration |
| `UsePostgres(dataSource, schema)` | Bilrost disposes it | You built the source; shared pool |
| `UsePostgres(sp => source, schema)` | The application | Aspire, keyed services, fixture |
| `UseRegistrar<TRegistrar>(...)` / `UseRelational(...)` | As above | Your own provider, shared composition root |
| `AddBilrostPostgres(connectionName, ...)` | Aspire | Aspire service, one call |

All shapes take `schemaName`, which is `bilrost` by default. `EnsureSchemaOnStartup()`, `AddTelemetry()`,
and `AddHealthCheck()` are independent of the shape you pick.

## Registering MySQL and MariaDB

MySQL and MariaDB share the `MySqlConnector` driver, so both take the same `MySqlDataSource` and the
same three shapes. `UseMariaDb` is the named alias of `UseMySql`; the dialect picked by
`MariaDbRelationalRegistrar` is the MariaDB flavour.

### Connection string

Bilrost builds the pool from the string and registers the `MySqlDataSource` for injection.

```csharp
builder.Services.AddBilrost(x => x
    .UseMySql("Server=db;Port=3306;Database=batch;User Id=batch;Password=batch", schemaName: "bilrost")
    .EnsureSchemaOnStartup()
    .AddJob<ImportJob>());

// MariaDB-flavoured configuration: same behaviour.
x.UseMariaDb(connectionString, "bilrost");
```

### MySqlDataSource you built

Use this when the pool needs your credentials, your pooling settings, your tracing. The batch tables and
your application queries share that one pool, and `GetRequiredService<MySqlDataSource>()` returns the
same instance the batch uses. The provider disposes the source at shutdown.

```csharp
var dataSource = new MySqlDataSourceBuilder(connectionString)
    .UseName("batch")
    .Build();

builder.Services.AddBilrost(x => x
    .UseMySql(dataSource, schemaName: "bilrost")
    .EnsureSchemaOnStartup()
    .AddJob<ImportJob>());
```

### MySqlDataSource resolved at build time

Use this when someone else registers the source: `AddMySqlDataSource`, `AddKeyedMySqlDataSource`, a module
your application already owns, a test fixture. Bilrost does not register the source in this shape; the
application keeps registering it as it likes, and owns its lifetime.

```csharp
builder.Services.AddBilrost(x => x
    .UseMySql(sp => sp.GetRequiredService<MySqlDataSource>(), schemaName: "bilrost"));

// Keyed source.
builder.Services.AddBilrost(x => x
    .UseMySql(sp => sp.GetRequiredKeyedService<MySqlDataSource>("batch"), "bilrost"));
```

### Generic registrar

`MySqlRelationalRegistrar` and `MariaDbRelationalRegistrar` both report `ProviderName` `"mysql"`. Pick the
registrar whose dialect matches the engine.

```csharp
builder.Services.AddBilrost(x => x
    .UseRegistrar<MySqlRelationalRegistrar>(connectionString, "bilrost"));

x.UseRelational(new MariaDbRelationalRegistrar(), dataSource, "bilrost");
x.UseRelational(new MySqlRelationalRegistrar(), sp => sp.GetRequiredService<MySqlDataSource>(), "bilrost");
```

### Aspire

There is no Aspire client component for MySQL, so `AddBilrostMySql` reads the connection string that the
AppHost injects through `WithReference` and registers the relational set; the pool stays the driver's.

```csharp
builder.AddBilrostMySql("mysql", schemaName: "bilrost", configure: x => x.AddJob<ImportJob>());

// MariaDB flavour of the same call.
builder.AddBilrostMariaDb("mariadb", "bilrost", x => x.AddJobWorker<ImportJob>());
```

See [Aspire](./aspire.md) for the AppHost side.

### Summary

| Shape | Who owns the pool | When it applies |
|---|---|---|
| `UseMySql(connectionString, schema)` / `UseMariaDb(...)` | Bilrost | Simple hosts, one connection string |
| `UseMySql(dataSource, schema)` | Bilrost disposes it | You built the source; shared pool |
| `UseMySql(sp => source, schema)` | The application | `AddMySqlDataSource`, keyed services, fixture |
| `UseRegistrar<TRegistrar>(...)` / `UseRelational(...)` | As above | Your own provider, shared composition root |
| `AddBilrostMySql(connectionName, ...)` | The driver, from configuration | Aspire service, one call |

## Metadata tables

The schema contains:

- `BATCH_JOB_INSTANCE`
- `BATCH_JOB_EXECUTION`
- `BATCH_JOB_EXECUTION_PARAMS`
- `BATCH_JOB_EXECUTION_CONTEXT`
- `BATCH_STEP_EXECUTION`
- `BATCH_STEP_EXECUTION_CONTEXT`

Provider-specific sequences or identity mechanisms allocate metadata IDs. PostgreSQL and SQL Server
use native sequences. SQLite, MySQL, and MariaDB use auto-increment columns; their generated schema
also includes a seeded `BATCH_SEQUENCE` counter table.

## Context size

Execution contexts are serialized as JSON. The default limit is 64,000 bytes. Keep cursors and
watermarks compact; a large business payload belongs in an application data store, not in batch
metadata. MySQL/MariaDB supports a larger provider maximum, but raising limits should be an explicit
operational decision.

## In-memory repository

`UseInMemory()` is useful for examples and tests. Its metadata is process-local and is lost when the
host exits, so it is not a substitute for a relational repository when jobs must be restartable after
deployment or machine failure.
