# Relational persistence

Bilrost's relational repository stores job instances, job executions, parameters, execution contexts,
step executions, and step contexts. The schema follows the `BATCH_*` table naming convention and is
created by the provider's schema initializer.

## Configure a provider

Select one provider package and configure it through the Bilrost builder:

```csharp
builder.Services.AddBilrost(options => options
    .UsePostgres(
        builder.Configuration.GetConnectionString("batch"),
        schemaName: "bilrost")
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

## Sharing a connection pool

PostgreSQL accepts an `NpgsqlDataSource` you built, so the batch tables and your application queries
use one pool, with your own instrumentation, retries, and credentials:

```csharp
var dataSource = new NpgsqlDataSourceBuilder(connectionString)
    .WithMetrics()
    .Build();

builder.Services.AddBilrost(options => options
    .UsePostgres(dataSource, schemaName: "bilrost")
    .EnsureSchemaOnStartup()
    .AddJob<ImportJob>());
```

The `NpgsqlDataSource` is registered for injection, and the provider disposes it at shutdown. Do not
dispose it yourself while the host is running.

When the data source is registered by someone else — Aspire, keyed services, a test fixture — resolve
it when the service provider is built:

```csharp
builder.Services.AddBilrost(options => options
    .UsePostgres(sp => sp.GetRequiredService<NpgsqlDataSource>(), schemaName: "bilrost"));
```

`AddBilrostPostgres("bilrost")` in the Aspire package does exactly this, so the Aspire health check and
OpenTelemetry instrumentation cover the batch connections too. Only PostgreSQL implements the data
source path; the other providers register from a connection string, and the shared data source is
registered through the provider package (for example `services.AddMySqlDataSource(...)`).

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
