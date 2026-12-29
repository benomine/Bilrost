# Relational persistence

Bifrost's relational repository stores job instances, job executions, parameters, execution contexts,
step executions, and step contexts. The schema follows the `BATCH_*` table naming convention and is
created by the provider's schema initializer.

## Configure a provider

Select one provider package and configure it through the Bifrost builder:

```csharp
builder.Services.AddBifrost(options => options
    .UsePostgres(
        builder.Configuration.GetConnectionString("batch"),
        schemaName: "batch")
    .EnsureSchemaOnStartup()
    .AddJob<ImportJob>());
```

`EnsureSchemaOnStartup()` asks Bifrost to create the metadata schema during host startup. In
production, ensure the application's database identity has the permissions required by your chosen
schema-management strategy.

The schema name is `batch` by default. SQL Server and PostgreSQL use a database schema; MySQL and
MariaDB qualify tables with a schema/table prefix. SQLite stores its metadata in a SQLite database
file. See [providers](../reference/packages.md#database-providers) for details.

## Metadata tables

The schema contains:

- `BATCH_JOB_INSTANCE`
- `BATCH_JOB_EXECUTION`
- `BATCH_JOB_EXECUTION_PARAMS`
- `BATCH_JOB_EXECUTION_CONTEXT`
- `BATCH_STEP_EXECUTION`
- `BATCH_STEP_EXECUTION_CONTEXT`

Provider-specific sequences or identity mechanisms allocate metadata IDs. SQLite emulates sequences
with a `BATCH_SEQUENCE` table. PostgreSQL and SQL Server use native sequences; MySQL/MariaDB use
provider-specific identity behavior.

## Context size

Execution contexts are serialized as JSON. The default limit is 64,000 bytes. Keep cursors and
watermarks compact; a large business payload belongs in an application data store, not in batch
metadata. MySQL/MariaDB supports a larger provider maximum, but raising limits should be an explicit
operational decision.

## In-memory repository

`UseInMemory()` is useful for examples and tests. Its metadata is process-local and is lost when the
host exits, so it is not a substitute for a relational repository when jobs must be restartable after
deployment or machine failure.
