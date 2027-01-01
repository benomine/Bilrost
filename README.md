# Bilrost

![Bilrost logo](https://raw.githubusercontent.com/benomine/Bilrost/main/assets/bilrost-logo-small.png)

A **Spring Batch–style batch framework for .NET**, built for `net10.0` and `net11.0` (SDK 11.0.101).
Job/step execution with persistent metadata, restartability, chunk-oriented processing, retry/skip
policies, listeners, first-class telemetry, and out-of-the-box persistence for **MSSQL**, **PostgreSQL**,
**SQLite** and **MySQL / MariaDB** — plus first-class **Aspire** support.
The `Bilrost.Dashboard` package also provides a read-only Fluent UI Blazor dashboard for ASP.NET Core.

The name *Bilrost* is the rainbow bridge in Norse mythology: the bridge between the systems you run and
the systems you write to, one chunk at a time.

## Why

Spring Batch's model is battle-tested: job instances, job executions, step executions, execution context,
chunk-oriented commits, restartable steps, skip/retry limits. Bilrost ports that model to .NET idiom
(`ValueTask`, `Span`/`Memory`, `ArrayPool`, `IAsyncEnumerable`, DI, `ActivitySource`/`Meter`, Aspire),
with no reflection in the hot path and AOT-friendly source-generated JSON.

## Quick start (console, worker, ASP.NET Core)

```csharp
using Bilrost;
using Bilrost.Extensions.DependencyInjection;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddBilrost(x => x
    .UsePostgres(builder.Configuration.GetConnectionString("batch"), schemaName: "bilrost")
    .EnsureSchemaOnStartup()
    .UseChunkSize(500)
    .AddJob<ImportJob>()
    .AddJobWorker<ImportJob>(parameters: "run.id=1 file=orders.csv")
    .AddTelemetry()
    .AddHealthCheck());

var host = builder.Build();
host.Run();
```

A job is built with the fluent builders, mirroring Spring's DSL:

```csharp
using Bilrost;

public sealed class ImportJob : IJob
{
    public string Name => "import";

    public IStep[] Steps => [
        Batch.Step("import-orders")
            .Chunk(500)
            .Reader(new FixedWidthItemReader<Order>(stream, columns, MapOrder))
            .Processor<Order, Order>(new DedupProcessor())
            .Writer(new DbBatchItemWriter<Order>(connection, "insert order", Bind))
            .Retry<IOException>(maxAttempts: 3)
            .Skip<FormatException>(limit: 10)
            .Build(),
    ];
}
```

Restartability: launching the same job with the same **identifying** `JobParameters` reuses the same
`JobInstance`, and steps whose last execution completed are skipped on restart. The execution context
(cursor, line number, keyset watermark) is persisted, so a reader resumes exactly where it stopped.

## Modules

| Package | What it gives you |
|---|---|
| `Bilrost` | Core contracts + engine: jobs, steps, flows, chunk loop, retry/skip, listeners, in-memory repository |
| `Bilrost.Data` | Relational `JobRepository`/`JobExplorer` with dialect abstraction, `BATCH_*` schema, source-generated JSON context |
| `Bilrost.Data.SqlServer` | MSSQL dialect, DI registration, schema init |
| `Bilrost.Data.Postgres` | PostgreSQL dialect, DI registration, schema init |
| `Bilrost.Data.Sqlite` | SQLite dialect (WAL, `busy_timeout`, sequence emulation), DI registration, schema init |
| `Bilrost.Data.MySql` | MySQL / MariaDB dialect (backtick quoting, `LONGTEXT`, `DATETIME(6)`, `LAST_INSERT_ID` sequences, `utf8mb4`), DI registration, schema init |
| `Bilrost.Extensions.DependencyInjection` | Fluent `AddBilrost(x => …)` for console, worker, ASP.NET Core |
| `Bilrost.Dashboard` | Read-only Fluent UI Blazor dashboard for registered jobs and persisted executions |
| `Bilrost.Csv` | CSV reader/writer on **Sep** (span-native CSV engine) |
| `Bilrost.Excel` | Excel (xlsx) reader/writer on **MiniExcel** |
| `Bilrost.FixedWidth` | Fixed-width flat files: column spans, spaces **and** tabs as padding, zero-padding columns |
| `Bilrost.Mapping` | One `[Field]` attribute describing a record field once: position, width, format, column, type |
| `Bilrost.Csv.SourceGenerators` | Analyzer package emitting the CSV row mapper and `NewCsvReader` from `[Field]` |
| `Bilrost.FixedWidth.SourceGenerators` | Analyzer package emitting the column set, line mapper, line writer, and both factories from `[Field]` |
| `Bilrost.Excel.SourceGenerators` | Analyzer package emitting the Excel row mapper and `NewExcelReader` from `[Field]` |
| `Bilrost.Data.SourceGenerators` | Analyzer package emitting the `DbParameter` array, the value binder, and `NewDbWriter` from `[Field]` |
| `Bilrost.Telemetry` | OpenTelemetry bridge over `ActivitySource`/`Meter` |
| `Bilrost.Aspire` | Aspire runtime: `AddBilrostPostgres` / `AddBilrostSqlServer` / `AddBilrostMySql` / `AddBilrostMariaDb` / `AddBilrostSqlite` on `IHostApplicationBuilder`, connection-string-by-name extensions, OpenTelemetry bridge |
| `Bilrost.Aspire.Hosting` | Aspire AppHost: `AddBilrostPostgres` / `AddBilrostSqlServer` / `AddBilrostMySql` / `AddBilrostMariaDb` / `AddBilrostSqlite` resources, `WithBilrostReference` |
| `Bilrost.Testing` | TUnit fixtures over Testcontainers (MSSQL, PostgreSQL), SQLite file harness, in-memory harness, assertions |

For installation, host authorization, and the runnable ASP.NET Core sample, see the
[dashboard guide](https://github.com/benomine/Bilrost/blob/main/docs/content/guides/dashboard.md).

## Telemetry

Bilrost instruments at **job/step/chunk boundaries only** (zero allocation in the item loop), using BCL
`ActivitySource` and `Meter`, no OpenTelemetry dependency in the core:

- `ActivitySource "Bilrost"`: `bilrost.job`, `bilrost.step`, `bilrost.chunk`
- `Meter "Bilrost"`: `bilrost.items.read`, `bilrost.items.written`, `bilrost.items.filtered`,
  `bilrost.items.skipped`, `bilrost.chunks.committed`, `bilrost.step.duration`, `bilrost.job.duration`

```csharp
builder.Services.AddBilrost(x => x.UseInMemory().AddJob<ImportJob>().AddTelemetry());

// OpenTelemetry bridge
builder.Services.AddOpenTelemetry().WithTracing(t => t.AddBilrostInstrumentation())
                                        .WithMetrics(m => m.AddBilrostMeters());
```


## Aspire

Service side (`Bilrost.Aspire`): one call wires the named connection string, the schema init, telemetry
and the health check. The connection name is exactly what an AppHost injects through `WithReference`.

```csharp
builder.AddBilrostPostgres("bilrost", configure: x => x.AddJob<ImportJob>().UseChunkSize(1000));
builder.AddBilrostSqlServer("sqlserver", "bilrost");
builder.AddBilrostMySql("mariadb");
builder.AddBilrostSqlite("sqlite");
builder.Services.AddOpenTelemetry().WithBilrostTelemetry();
```

The `...ByConnection` extensions read the connection string by name inside the fluent builder, so a plain
host and an Aspire service keep the same registration shape:

```csharp
builder.Services.AddBilrost(builder.Configuration, x => x.UsePostgresByConnection("bilrost").AddJob<ImportJob>());
```

AppHost side (`Bilrost.Aspire.Hosting`): resources with a Bilrost database-name convention.

```csharp
var postgres = builder.AddBilrostPostgres("postgres");   // Postgres server + the "bilrost" database
var sqlserver = builder.AddBilrostSqlServer("sqlserver");
var mariadb = builder.AddBilrostMariaDb("mariadb");      // mariadb:11.4 image
var sqlite = builder.AddBilrostSqlite("sqlite");         // file under <apphost>/bilrost-data

builder.AddProject<Projects.Importer>("importer").WithBilrostReference(postgres, "bilrost");
```

`AddBilrostSqlite` declares a `BilrostSqliteResource` (`IResourceWithConnectionString`), so projects and
containers get `ConnectionStrings__bilrost` pointing at a file path, with no container involved.

## Persistence schema

Six tables with the canonical `BATCH_*` layout: `BATCH_JOB_INSTANCE`, `BATCH_JOB_EXECUTION`,
`BATCH_JOB_EXECUTION_PARAMS`, `BATCH_JOB_EXECUTION_CONTEXT`, `BATCH_STEP_EXECUTION`,
`BATCH_STEP_EXECUTION_CONTEXT`, with sequences `BATCH_JOB_SEQ`, `BATCH_JOB_ST_SEQ`, `BATCH_STEP_SEQ`
(SQLite emulates sequences with a `BATCH_SEQUENCE` table and `UPDATE ... RETURNING`, MySQL / MariaDB with
`LAST_INSERT_ID()`, PostgreSQL / MSSQL with native sequences. MySQL and MariaDB prefix the tables with
`<schema>_<table>`; PostgreSQL and MSSQL create a real schema, with one schema name per provider.
Timestamps are stored as `DATETIME(6)`
(MySQL / MariaDB), `TIMESTAMP` (PostgreSQL) and `DATETIME2` (MSSQL), read back as UTC instants.

## Tests (TUnit + MTP)

Test projects are Microsoft Testing Platform console apps (`IsTestingPlatformApplication=true`), written
with **TUnit**:

```powershell
dotnet test tests/Bilrost.Core.Tests/Bilrost.Core.Tests.csproj -c Release   # unit tests, no container
dotnet test tests/Bilrost.Integration.Tests/Bilrost.Integration.Tests.csproj -c Release
```

Integration tests use the `Bilrost.Testing` fixtures (`PostgresFixture`, `MssqlFixture`, `MySqlFixture`,
`MariaDbFixture`, `SqliteFileFixture`, `InMemoryFixture`), shared per test session
(`[ClassDataSource<TFixture>(Shared = SharedType.PerTestSession)]` + `[NotInParallel]`). A fixture starts a
Testcontainers container through the podman/docker npipe (`podman machine start` exposes
`\\.\pipe\docker_engine`; no `DOCKER_HOST` needed) and leaves `Available = false` when no engine is
reachable, so the test skips. Set `BILROST_TEST_POSTGRES`, `BILROST_TEST_MSSQL`, `BILROST_TEST_MYSQL`
or `BILROST_TEST_MARIADB` to an already-running server and the fixture uses that connection, preparing
the isolated `bilrost_test` schema. SQLite tests run in-process on a temp file.

## Mutation testing

Mutato is pinned as a local .NET tool. Restore it and run the configured mutation suite from the
repository root:

```powershell
dotnet tool restore
dotnet tool run mutato doctor
dotnet tool run mutato
```

`.mutato/config.json` targets the non-Aspire libraries and their unit test projects. Aspire and
integration test projects are intentionally excluded. For a focused run, pass one project pair:

```powershell
dotnet tool run mutato --project src/Bilrost.FixedWidth/Bilrost.FixedWidth.csproj --test-project tests/Bilrost.FixedWidth.Tests/Bilrost.FixedWidth.Tests.csproj
```

The mutation workflow scores changed lines on pull requests and the full configured codebase weekly.
It publishes the score and survivors in the GitHub Actions summary and attaches the HTML report;
survivors are reported but do not fail the job unless a score threshold is configured.

## Samples

Deferred: the `samples/` projects are not in the solution build yet. Planned shape:
`samples/Bilrost.Sample.Worker` (console worker on SQLite) and `samples/Bilrost.Sample.Aspire`
(AppHost + service on PostgreSQL, health checks and telemetry), driven by `Bilrost.Aspire` and
`Bilrost.Aspire.Hosting`.

## Build

```powershell
dotnet build Bilrost.slnx -c Release          # net10.0 + net11.0
dotnet pack Bilrost.slnx -c Release -o artifacts/nupkg
```

CI: `.github/workflows/build.yml` (build + pack), `test.yml` (unit tests, then integration tests
against live MSSQL/PostgreSQL service containers), `release.yml` (pack + NuGet publish + GitHub release
on `v*` tags).

## Design notes

See [`ARCHITECTURE.md`](https://github.com/benomine/Bilrost/blob/main/ARCHITECTURE.md) for the full contract: project layout, core interfaces, engine
semantics (restart, stop, skip during write phase), dialect hooks, Aspire API, testing fixtures,
performance rules.

## License

[MIT](https://github.com/benomine/Bilrost/blob/main/LICENSE.md).
