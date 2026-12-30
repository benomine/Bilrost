# Bifrost

<p align="center">
  <img src="assets/bifrost-icon.png" alt="Bifrost logo" width="144" />
</p>

A **Spring Batch–style batch framework for .NET**, built for `net10.0` and `net11.0` (SDK 11.0.101).
Job/step execution with persistent metadata, restartability, chunk-oriented processing, retry/skip
policies, listeners, first-class telemetry, and out-of-the-box persistence for **MSSQL**, **PostgreSQL**,
**SQLite** and **MySQL / MariaDB** — plus first-class **Aspire** support.
The `Bifrost.Dashboard` package also provides a read-only Fluent UI Blazor dashboard for ASP.NET Core.

The name *Bifrost* is the rainbow bridge in Norse mythology: the bridge between the systems you run and
the systems you write to, one chunk at a time.

## Why

Spring Batch's model is battle-tested: job instances, job executions, step executions, execution context,
chunk-oriented commits, restartable steps, skip/retry limits. Bifrost ports that model to .NET idiom
(`ValueTask`, `Span`/`Memory`, `ArrayPool`, `IAsyncEnumerable`, DI, `ActivitySource`/`Meter`, Aspire),
with no reflection in the hot path and AOT-friendly source-generated JSON.

## Quick start (console, worker, ASP.NET Core)

```csharp
using Bifrost;
using Bifrost.Extensions.DependencyInjection;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddBifrost(x => x
    .UsePostgres(builder.Configuration.GetConnectionString("batch"), schemaName: "bifrost")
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
using Bifrost;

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
| `Bifrost` | Core contracts + engine: jobs, steps, flows, chunk loop, retry/skip, listeners, in-memory repository |
| `Bifrost.Data` | Relational `JobRepository`/`JobExplorer` with dialect abstraction, `BATCH_*` schema, source-generated JSON context |
| `Bifrost.Data.SqlServer` | MSSQL dialect, DI registration, schema init |
| `Bifrost.Data.Postgres` | PostgreSQL dialect, DI registration, schema init |
| `Bifrost.Data.Sqlite` | SQLite dialect (WAL, `busy_timeout`, sequence emulation), DI registration, schema init |
| `Bifrost.Data.MySql` | MySQL / MariaDB dialect (backtick quoting, `LONGTEXT`, `DATETIME(6)`, `LAST_INSERT_ID` sequences, `utf8mb4`), DI registration, schema init |
| `Bifrost.Extensions.DependencyInjection` | Fluent `AddBifrost(x => …)` for console, worker, ASP.NET Core |
| `Bifrost.Dashboard` | Read-only Fluent UI Blazor dashboard for registered jobs and persisted executions |
| `Bifrost.Csv` | CSV reader/writer on **Sep** (span-native CSV engine) |
| `Bifrost.Excel` | Excel (xlsx) reader/writer on **MiniExcel** |
| `Bifrost.FixedWidth` | Fixed-width flat files: column spans, spaces **and** tabs as padding, zero-padding columns |
| `Bifrost.Telemetry` | OpenTelemetry bridge over `ActivitySource`/`Meter` |
| `Bifrost.Aspire` | Aspire runtime: `AddBifrostPostgres` / `AddBifrostSqlServer` / `AddBifrostMySql` / `AddBifrostMariaDb` / `AddBifrostSqlite` on `IHostApplicationBuilder`, connection-string-by-name extensions, OpenTelemetry bridge |
| `Bifrost.Aspire.Hosting` | Aspire AppHost: `AddBifrostPostgres` / `AddBifrostSqlServer` / `AddBifrostMySql` / `AddBifrostMariaDb` / `AddBifrostSqlite` resources, `WithBifrostReference` |
| `Bifrost.Testing` | TUnit fixtures over Testcontainers (MSSQL, PostgreSQL), SQLite file harness, in-memory harness, assertions |

For installation, host authorization, and the runnable ASP.NET Core sample, see the
[dashboard guide](docs/content/guides/dashboard.md).

## Telemetry

Bifrost instruments at **job/step/chunk boundaries only** (zero allocation in the item loop), using BCL
`ActivitySource` and `Meter`, no OpenTelemetry dependency in the core:

- `ActivitySource "Bifrost"`: `bifrost.job`, `bifrost.step`, `bifrost.chunk`
- `Meter "Bifrost"`: `bifrost.items.read`, `bifrost.items.written`, `bifrost.items.filtered`,
  `bifrost.items.skipped`, `bifrost.chunks.committed`, `bifrost.step.duration`, `bifrost.job.duration`

```csharp
builder.Services.AddBifrost(x => x.UseInMemory().AddJob<ImportJob>().AddTelemetry());

// OpenTelemetry bridge
builder.Services.AddOpenTelemetry().WithTracing(t => t.AddBifrostInstrumentation())
                                        .WithMetrics(m => m.AddBifrostMeters());
```


## Aspire

Service side (`Bifrost.Aspire`): one call wires the named connection string, the schema init, telemetry
and the health check. The connection name is exactly what an AppHost injects through `WithReference`.

```csharp
builder.AddBifrostPostgres("bifrost", configure: x => x.AddJob<ImportJob>().UseChunkSize(1000));
builder.AddBifrostSqlServer("sqlserver", "bifrost");
builder.AddBifrostMySql("mariadb");
builder.AddBifrostSqlite("sqlite");
builder.Services.AddOpenTelemetry().WithBifrostTelemetry();
```

The `...ByConnection` extensions read the connection string by name inside the fluent builder, so a plain
host and an Aspire service keep the same registration shape:

```csharp
builder.Services.AddBifrost(builder.Configuration, x => x.UsePostgresByConnection("bifrost").AddJob<ImportJob>());
```

AppHost side (`Bifrost.Aspire.Hosting`): resources with a Bifrost database-name convention.

```csharp
var postgres = builder.AddBifrostPostgres("postgres");   // Postgres server + the "bifrost" database
var sqlserver = builder.AddBifrostSqlServer("sqlserver");
var mariadb = builder.AddBifrostMariaDb("mariadb");      // mariadb:11.4 image
var sqlite = builder.AddBifrostSqlite("sqlite");         // file under <apphost>/bifrost-data

builder.AddProject<Projects.Importer>("importer").WithBifrostReference(postgres, "bifrost");
```

`AddBifrostSqlite` declares a `BifrostSqliteResource` (`IResourceWithConnectionString`), so projects and
containers get `ConnectionStrings__bifrost` pointing at a file path, with no container involved.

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
dotnet test tests/Bifrost.Core.Tests/Bifrost.Core.Tests.csproj -c Release   # unit tests, no container
dotnet test tests/Bifrost.Integration.Tests/Bifrost.Integration.Tests.csproj -c Release
```

Integration tests use the `Bifrost.Testing` fixtures (`PostgresFixture`, `MssqlFixture`, `MySqlFixture`,
`MariaDbFixture`, `SqliteFileFixture`, `InMemoryFixture`), shared per test session
(`[ClassDataSource<TFixture>(Shared = SharedType.PerTestSession)]` + `[NotInParallel]`). A fixture starts a
Testcontainers container through the podman/docker npipe (`podman machine start` exposes
`\\.\pipe\docker_engine`; no `DOCKER_HOST` needed) and leaves `Available = false` when no engine is
reachable, so the test skips. Set `BIFROST_TEST_POSTGRES`, `BIFROST_TEST_MSSQL`, `BIFROST_TEST_MYSQL`
or `BIFROST_TEST_MARIADB` to an already-running server and the fixture uses that connection, preparing
the isolated `bifrost_test` schema. SQLite tests run in-process on a temp file.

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
dotnet tool run mutato --project src/Bifrost.FixedWidth/Bifrost.FixedWidth.csproj --test-project tests/Bifrost.FixedWidth.Tests/Bifrost.FixedWidth.Tests.csproj
```

The mutation workflow scores changed lines on pull requests and the full configured codebase weekly.
It publishes the score and survivors in the GitHub Actions summary and attaches the HTML report;
survivors are reported but do not fail the job unless a score threshold is configured.

## Samples

Deferred: the `samples/` projects are not in the solution build yet. Planned shape:
`samples/Bifrost.Sample.Worker` (console worker on SQLite) and `samples/Bifrost.Sample.Aspire`
(AppHost + service on PostgreSQL, health checks and telemetry), driven by `Bifrost.Aspire` and
`Bifrost.Aspire.Hosting`.

## Build

```powershell
dotnet build Bifrost.slnx -c Release          # net10.0 + net11.0
dotnet pack Bifrost.slnx -c Release -o artifacts/nupkg
```

CI: `.github/workflows/build.yml` (build + pack), `test.yml` (unit tests, then integration tests
against live MSSQL/PostgreSQL service containers), `release.yml` (pack + NuGet publish + GitHub release
on `v*` tags).

## Design notes

See [`ARCHITECTURE.md`](ARCHITECTURE.md) for the full contract: project layout, core interfaces, engine
semantics (restart, stop, skip during write phase), dialect hooks, Aspire API, testing fixtures,
performance rules.

## License

[MIT](LICENSE.md).
