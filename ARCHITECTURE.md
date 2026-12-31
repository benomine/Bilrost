# Bifrost — architecture contract

Spring-Batch-style batch framework for .NET. Multi-targets `net10.0;net11.0` (SDK 11.0.101).
Tests are **TUnit in Microsoft Testing Platform (MTP) mode**. Containers run on **Podman** (docker-compatible
npipe, TestContainers 4.17).

This file is the **contract**: implementations must use exactly these names/signatures. The core
contract lives in `src/Bifrost/Core/*.cs` (already compiling) — read it before implementing.

## 1. Project layout

| Project | Namespace | Depends on |
|---|---|---|
| `src\Bifrost` | `Bifrost` | BCL only |
| `src\Bifrost.Extensions.DependencyInjection` | `Bifrost.Extensions.DependencyInjection` | Core |
| `src\Bifrost.Data` | `Bifrost.Data` | Core |
| `src\Bifrost.Data.SqlServer` | `Bifrost.Data.SqlServer` | Data + Microsoft.Data.SqlClient |
| `src\Bifrost.Data.Postgres` | `Bifrost.Data.Postgres` | Data + Npgsql |
| `src\Bifrost.Data.Sqlite` | `Bifrost.Data.Sqlite` | Data + Microsoft.Data.Sqlite |
| `src\Bifrost.Data.MySql` | `Bifrost.Data.MySql` | Data + MySqlConnector |
| `src\Bifrost.Data.MariaDb` | `Bifrost.Data.MariaDb` | Data + MySqlConnector |
| `src\Bifrost.Aspire` | `Bifrost.Aspire` | Core, DI, Data + all providers |
| `src\Bifrost.Aspire.Hosting` | `Bifrost.Aspire.Hosting` | Data + providers + Aspire.Hosting |
| `src\Bifrost.Testing` | `Bifrost.Testing` | Core, Data, providers, Testcontainers, TUnit.Core |
| `tests\Bifrost.Core.Tests` | `Bifrost.Core.Tests` | Core, Testing, TUnit |
| `tests\Bifrost.Data.Tests` | `Bifrost.Data.Tests` | Data, Sqlite, Testing, TUnit |
| `tests\Bifrost.Data.Sqlite.Tests` | `Bifrost.Data.Sqlite.Tests` | Sqlite, Testing, TUnit |
| `tests\Bifrost.Extensions.DependencyInjection.Tests` | `Bifrost.Extensions.DependencyInjection.Tests` | DI, Data providers, Testing, TUnit |
| `tests\Bifrost.Csv.Tests` | `Bifrost.Csv.Tests` | Csv, Testing, TUnit |
| `tests\Bifrost.Excel.Tests` | `Bifrost.Excel.Tests` | Excel, TUnit |
| `tests\Bifrost.FixedWidth.Tests` | `Bifrost.FixedWidth.Tests` | FixedWidth, TUnit |
| `tests\Bifrost.Telemetry.Tests` | `Bifrost.Telemetry.Tests` | Telemetry, DI, Testing, TUnit |
| `tests\Bifrost.Aspire.Tests` | `Bifrost.Aspire.Tests` | Aspire, Testing, TUnit |
| `tests\Bifrost.Aspire.Hosting.Tests` | `Bifrost.Aspire.Hosting.Tests` | Aspire.Hosting, TUnit |
| `tests\Bifrost.Testing.Tests` | `Bifrost.Testing.Tests` | Testing, TUnit |
| `tests\Bifrost.Integration.Tests` | `Bifrost.Integration.Tests` | All src, TUnit |
| `samples\Bifrost.Sample.AspNetCore` | `Bifrost.Sample.AspNetCore` | Dashboard, SQLite, DI |
| `samples\Bifrost.Sample.Worker` | `Bifrost.Samples.Worker` | Core, DI, Sqlite, Hosting |
| `samples\Bifrost.Sample.Aspire\...AppHost` | `Bifrost.Samples.Aspire` | Aspire.Hosting |
| `samples\Bifrost.Sample.Aspire\...Service` | `Bifrost.Samples.Aspire.Service` | Aspire, Postgres |

Shared test fixtures live in `tests\Bifrost.Tests.Shared` and are linked only into the test
projects that use them.

Central package versions are in `Directory.Packages.props` (`$(AspireVersion)` 17.0.2,
`$(TestcontainersVersion)` 4.17.0, `$(TUnitVersion)` 1.95.10, `$(SqlClientVersion)` 7.1.1,
`$(MsExtVersion)` 11.0.1). csproj files exist and reference packages **without** versions.

## 2. Core contract (already written — do not change signatures)

`src\Bifrost\Core\`: `Status.cs` (JobStatus, StepStatus, ExitStatus), `JobParameters.cs`
(JobParameter, JobParameters, JobParametersBuilder, IJobParametersIncrementer, RunIdIncrementer),
`ExecutionContext.cs` (ExecutionContext, IExecutionContextSerializer), `Executions.cs` (JobInstance,
StepConfiguration, StepMetrics, JobExecution, StepExecution, StepExecutionId, Duration),
`Items.cs` (IItemReader, IItemProcessor, IItemWriter, ItemReaderDelegate, ItemProcessorDelegate,
ItemWriterDelegate, MemoryItemReader, AsyncEnumerableItemReader, CompositeItemWriter, ItemWriterAdapter),
`Chunk.cs` (Chunk<T> pooled buffer + IChunkProvider), `Listeners.cs` (IChunkContext,
IJobExecutionListener, IStepExecutionListener, IChunkListener, IItemReadListener, IItemProcessListener,
IItemWriteListener, IRetryListener, ISkipListener), `ExceptionHandling.cs` (FilterOutcome,
IExceptionFilter, IExceptionClassifier, RetryContext, SkipContext, IRetryPolicy, ISkipPolicy,
NoRetryPolicy, SimpleRetryPolicy, CompositeSkipPolicy, ExceptionClassifier, NoRetryException,
NoSkipException), `Abstractions.cs` (IStep, IJob, IFlow, IJobRepository, IJobExplorer, IJobLauncher,
IJobRegistry, IJobOperator).

## 3. Engine to implement in `src\Bifrost\` (namespaces `Bifrost`, `Bifrost.Engine`)

```csharp
// Chunk-oriented step. chunkSize = items committed per transaction.
public sealed class ChunkStep<TIn, TOut> : IStep
{
    public ChunkStep(string name, IItemReader<TIn> reader, IItemProcessor<TIn, TOut> processor,
                     IItemWriter<TOut> writer, IJobRepository repository, int chunkSize = 100,
                     StepExecutionListenerAggregator? listeners = null,
                     IRetryPolicy? retryPolicy = null, ISkipPolicy? skipPolicy = null,
                     IChunkListener? chunkListener = null);
    string Name { get; }
    ValueTask<StepExecution> StartAsync(StepExecution stepExecution, CancellationToken ct);
}
// Job that runs steps in order, honouring restart + stop, writing through IJobRepository.
public sealed class JobRunner : IJob
{
    public JobRunner(string name, IReadOnlyList<IStep> steps, IJobRepository repository,
                     IJobParametersIncrementer? runIncrementer = null,
                     IJobExecutionListener? listener = null, bool restartable = true);
}
// Flow control: sequence, split (parallel), decision, switch, while.
public interface IDecider { ExitStatus Decide(StepExecution lastStepExecution, JobExecution jobExecution); }
public sealed class FlowBuilder
{
    public FlowBuilder(string id);
    public FlowBuilder Next(IStep step, string? onCommitted = null);
    public FlowBuilder Split(Action<FlowBuilder> branchFactory, int? maxSize = null);
    public FlowBuilder Decision(IDecider decider, params (string state, IStep step)[] stateSteps);
    public FlowBuilder Switch(string onCommitted, params (int? count, IStep step)[] steps);
    public FlowBuilder While(Func<JobExecution, bool> condition, params IStep[] steps);
    public IFlow Build();
}
public sealed class DefaultJobLauncher : IJobLauncher
{
    public DefaultJobLauncher(IJobRepository repository, bool async = false);
    IJobRepository JobRepository { get; }
    ValueTask<JobExecution> StartAsync(IJob job, JobParameters parameters, CancellationToken ct);
}
public sealed class DefaultJobOperator : IJobOperator
{
    public DefaultJobOperator(IJobRegistry registry, IJobLauncher launcher, IJobExplorer explorer);
}
public sealed class InMemoryJobRepository : IJobRepository, IJobExplorer, IJobRegistry
{
    public InMemoryJobRepository();
    public int SnapshotCount { get; }   // commits, used by tests to prove checkpointing
}
```

Fluent builder API (`src\Bifrost\Builders.cs`, namespace `Bifrost`):

```csharp
public static class Batch
{
    public static StepBuilder<TIn, TOut> Step<TIn, TOut>(string name);
    public static JobBuilder Job(string name);
    public static FlowBuilder Flow(string id);
}
public sealed class StepBuilder<TIn, TOut>
{
    public StepBuilder<TIn, TOut> Chunk(int chunkSize);
    public StepBuilder<TIn, TOut> Reader(IItemReader<TIn> reader);
    public StepBuilder<TIn, TOut> Processor(IItemProcessor<TIn, TOut> processor);
    public StepBuilder<TIn, TOut> Writer(IItemWriter<TOut> writer);
    public StepBuilder<TIn, TOut> Listener(IStepExecutionListener listener);
    public StepBuilder<TIn, TOut> ChunkListener(IChunkListener listener);
    public StepBuilder<TIn, TOut> Retry<TException>(int maxAttempts) where TException : Exception;
    public StepBuilder<TIn, TOut> Skip<TException>(int limit) where TException : Exception;
    public IStep Build(IJobRepository repository);
}
public sealed class JobBuilder
{
    public JobBuilder Steps(params IStep[] steps);
    public JobBuilder Flow(IFlow flow);
    public JobBuilder Incrementer(IJobParametersIncrementer incrementer);
    public JobBuilder Listener(IJobExecutionListener listener);
    public JobBuilder Restartable(bool restartable);
    public IJob Build(IJobRepository repository);
}
```

## 4. Data layer (`src\Bifrost.Data`, namespace `Bifrost.Data`)

```csharp
public interface IConnectionFactory { System.Data.Common.DbConnection GetConnection(); ValueTask<System.Data.Common.DbConnection> OpenConnectionAsync(CancellationToken ct); }
public interface ISqlDialect
{
    string SchemaName { get; }
    string Qualify(string table);
    string QuoteIdentifier(string identifier);
    IReadOnlyList<string> CreateSchemaSql { get; }     // DDL, idempotent (IF NOT EXISTS / CREATE IF NOT EXISTS)
    IReadOnlyList<string> DropSchemaSql { get; }
    string NextIdSql { get; }                          // SELECT next value of sequence, dialect-specific
    string InsertJobInstanceSql, SelectJobInstanceSql, SelectJobExecutionSql, InsertJobExecutionSql,
           UpdateJobExecutionSql, InsertJobExecutionParamsSql, SelectJobExecutionParamsSql,
           InsertJobContextSql, UpdateJobContextSql, SelectJobContextSql,
           InsertStepExecutionSql, UpdateStepExecutionSql, SelectStepExecutionsSql,
           InsertStepContextSql, UpdateStepContextSql, SelectStepContextSql;
    int MaxContextBytes { get; }
    bool SupportsJsonColumn { get; }
}
public sealed class BatchSchemaInitializer
{
    public BatchSchemaInitializer(ISqlDialect dialect, IConnectionFactory factory);
    ValueTask EnsureSchemaAsync(CancellationToken ct);   // creates schema + tables + sequences
    ValueTask DropSchemaAsync(CancellationToken ct);
}
public sealed class JsonExecutionContextSerializer : IExecutionContextSerializer
// System.Text.Json source-generated (AOT-safe), UTF-8 span writes, size precomputed.
public sealed class RelationalJobRepository : IJobRepository, IJobExplorer
{
    public RelationalJobRepository(IConnectionFactory factory, ISqlDialect dialect,
                                   IExecutionContextSerializer serializer, RelationalJobRepositoryOptions? options = null);
}
public sealed class RelationalJobRepositoryOptions
{
    public int MaxContextBytes { get; init; } = 64_000;
    public bool AutoFlushOnStepUpdate { get; init; } = true;
}
public sealed class BatchOptions
{
    public string SchemaName { get; set; } = "bifrost";
    public int DefaultChunkSize { get; set; } = 100;
    public int MaxContextBytes { get; set; } = 64_000;
}
```

Canonical schema (columns must match across dialects; table prefix `BATCH_`):

```
BATCH_JOB_INSTANCE     (JOB_INSTANCE_ID BIGINT PK, VERSION BIGINT, JOB_NAME VARCHAR(100), JOB_KEY VARCHAR(256), UNIQUE(JOB_NAME, JOB_KEY))
BATCH_JOB_EXECUTION    (JOB_EXECUTION_ID BIGINT PK, VERSION, JOB_INSTANCE_ID FK, CREATE_TIME, START_TIME, END_TIME, STATUS, EXIT_CODE, EXIT_MESSAGE, JOB_CONFIGURATION_LOCATION)
BATCH_JOB_EXECUTION_PARAMS (JOB_EXECUTION_ID FK, KEY_NAME, TYPE_CODE VARCHAR(6), VALUE VARCHAR(250), IDENTIFYING CHAR(1))
BATCH_JOB_EXECUTION_CONTEXT (JOB_EXECUTION_ID FK, SHORT_CONTEXT CLOB/TEXT/NVARCHAR(max), ID)
BATCH_STEP_EXECUTION   (STEP_EXECUTION_ID BIGINT PK, VERSION, JOB_EXECUTION_ID FK, STEP_NAME, START_TIME, END_TIME, STATUS, COMMIT_COUNT, READ_COUNT, FILTER_COUNT, WRITE_COUNT, EXIT_CODE, EXIT_MESSAGE, READ_SKIP_COUNT, WRITE_SKIP_COUNT, PROCESS_SKIP_COUNT, ROLLBACK_COUNT, LAST_UPDATED)
BATCH_STEP_EXECUTION_CONTEXT (STEP_EXECUTION_ID FK, SHORT_CONTEXT, ID)
sequences/identities: BATCH_JOB_SEQ, BATCH_JOB_ST_SEQ, BATCH_STEP_SEQ
```

Dialect specifics: SqlServer `NVARCHAR(MAX)` + `CREATE SEQUENCE` (`NEXT VALUE FOR`), Postgres `TEXT` +
`CREATE SEQUENCE` (`nextval`), Sqlite `TEXT` + `INTEGER PRIMARY KEY` autoincrement emulated with a
`BATCH_SEQUENCE` table (`UPDATE ... RETURNING`), MySQL / MariaDB `LONGTEXT` + `AUTO_INCREMENT` with the
`LAST_INSERT_ID()` id-reading trick, `DATETIME(6)`, `utf8mb4` collation and `MAX_CONTEXT` up to
1_048_576 bytes (other dialects use 64_000). Sqlite: enable WAL, `busy_timeout=5000`, `foreign_keys=ON`.

Provider DI surface, identical shape in all three modules (namespace `Bifrost.Data.<Provider>`):

```csharp
```csharp
// provider module names, as compiled
public sealed class SqlServerSqlDialect : RelationalSqlDialect      // PostgresSqlDialect, SqliteSqlDialect, MySqlSqlDialect, MariaDbSqlDialect
public sealed class SqlServerConnectionFactory : IConnectionFactory // PostgresConnectionFactory, SqliteConnectionFactory, MySqlConnectionFactory, MariaDbConnectionFactory
public sealed class SqlServerRelationalRegistrar : IBifrostRelationalRegistrar   // one per provider
public static class BifrostSqlServerBuilderExtensions
{
    public static BifrostBuilder UseSqlServer(this BifrostBuilder builder, string connectionString, string schemaName = "bifrost");
    // UsePostgres lives in namespace Bifrost.Extensions.DependencyInjection (BifrostPostgresBuilderExtensions),
    // UseSqlite and UseMySql / UseMariaDb live in namespace Bifrost.Data.<Provider>.
}
```
}
```
The Aspire module wires providers through `IBifrostRelationalRegistrar` implementations:
`SqlServerRelationalRegistrar`, `PostgresRelationalRegistrar`, `SqliteRelationalRegistrar`,
`MySqlRelationalRegistrar`, `MariaDbRelationalRegistrar` — each supplies the connection factory, the dialect and the schema initializer.


## 5. Item readers/writers (`src\Bifrost\Items\`, namespace `Bifrost.Items`)

All Span-first; no per-item `string` allocation in the fast path; pooled buffers.

```csharp
public sealed class FlatFileItemReader<T> : IItemReader<T>
{
    public FlatFileItemReader(Stream stream, IRecordMapper<T> mapper, FlatFileReaderOptions? options = null);
    // Span<char> line slicing from a pooled char buffer, delimiter split without string allocation,
    // resume cursor persisted in ExecutionContext ("batch.reader.flatfile.line").
}
public interface IRecordMapper<T> { T Map(ReadOnlySpan<char> record, long line); }
public interface IRecordValidator<T> { bool Validate(T record); }
public sealed class DelimitedRecordMapper<T> : IRecordMapper<T>   // fields via Func<ReadOnlySpan<char>,T> per column
public sealed class TokenRecordMapper<T> : IRecordMapper<T>       // char delimiter
public sealed class FlatFileItemWriter<T> : IItemWriter<T>
{
    public FlatFileItemWriter(Stream stream, IRecordExtractor<T> extractor, FlatFileWriterOptions? options = null);
    // writes whole chunk from span to a pooled byte buffer, single stream write per chunk
}
public interface IRecordExtractor<T> { void Extract(T item, Span<char> destination, out int charsWritten); }
public sealed class FlatFileReaderOptions { int BufferSize = 64_000; string Delimiter=","; int SkipHeaderLines=1; bool SkipFooter; Encoding Encoding; }
public sealed class FlatFileWriterOptions { string Delimiter=","; string NewLine="\n"; bool WriteHeader; Encoding Encoding; int BufferSize=64_000; }
public sealed class PagedItemReader<T> : IItemReader<T>   // keyset pagination over a DbConnection via delegate factory
public sealed class DbBatchItemWriter<T> : IItemWriter<T> // one parameterized statement per chunk, span-bound params
public sealed class NoWriteItemReader<T> : IItemReader<T> // Spring "no write" flavour: reader only, chunk counted
```

## 6. Aspire first-class support (as compiled — canonical)

`src\Bifrost.Aspire` (runtime, namespace `Bifrost.Aspire`, net10.0 + net11.0):

```csharp
public static class BifrostAspireExtensions   // one call wires everything, returns the builder
{
    public static IHostApplicationBuilder AddBifrostPostgres(this IHostApplicationBuilder builder, string connectionName,
        string schemaName = "bifrost", Action<BifrostBuilder>? configure = null,
        Action<NpgsqlSettings>? configureSettings = null, bool healthCheck = true);
    public static IHostApplicationBuilder AddBifrostSqlServer(this IHostApplicationBuilder builder, string connectionName,
        string schemaName = "bifrost", Action<BifrostBuilder>? configure = null,
        Action<MicrosoftDataSqlClientSettings>? configureSettings = null, bool healthCheck = true);
    public static IHostApplicationBuilder AddBifrostMySql(this IHostApplicationBuilder builder, string connectionName,
        string schemaName = "bifrost", Action<BifrostBuilder>? configure = null, bool healthCheck = true);
    public static IHostApplicationBuilder AddBifrostMariaDb(...);    // same shape as AddBifrostMySql
    public static IHostApplicationBuilder AddBifrostSqlite(...);     // same shape
    public static IHostApplicationBuilder AddBifrostInMemory(this IHostApplicationBuilder builder,
        Action<BifrostBuilder>? configure = null);                   // no database: jobs + telemetry only
}

public static class BifrostAspireConnectionExtensions   // connection string read BY NAME
{
    public static BifrostBuilder UsePostgresByConnection(this BifrostBuilder builder, string connectionName, string schemaName = "bifrost");
    public static BifrostBuilder UseSqlServerByConnection(...);
    public static BifrostBuilder UseSqliteByConnection(...);
    public static BifrostBuilder UseMySqlByConnection(...);
    public static BifrostBuilder UseMariaDbByConnection(...);        // delegates to UseMySqlByConnection
}

public static class BifrostAspireOpenTelemetryExtensions
{
    public static OpenTelemetryBuilder WithBifrostTracing(this OpenTelemetryBuilder builder);   // AddSource("Bifrost", "bifrost.db")
    public static OpenTelemetryBuilder WithBifrostMetrics(this OpenTelemetryBuilder builder);    // AddMeter("Bifrost", "bifrost.db")
    public static OpenTelemetryBuilder WithBifrostTelemetry(this OpenTelemetryBuilder builder);  // both
}
```

Naming rule: the connection-name overloads are `UseXxxByConnection`, never `UseXxx(connectionName)`. The
provider modules already own `UsePostgres(string connectionString, string schemaName)` in
`Bifrost.Extensions.DependencyInjection`, and an overload taking a connection name created a CS0121
ambiguity; `ByConnection` keeps both surfaces unambiguous.

One call does: read `ConnectionStrings:<connectionName>` (throws a message pointing at
`WithBifrostReference` when missing), register the Aspire client component when one exists
(`AddNpgsqlDataSource`, `AddSqlServerClient`), then `AddBifrost(services, configuration, configure)` with
the provider registrar, `EnsureSchemaOnStartup()`, `AddTelemetry()`, and `AddHealthCheck()` when
`healthCheck` is true. **There is no Aspire client component for SQLite, MySQL, MariaDB**: `MySqlConnector`
and `Microsoft.Data.Sqlite` are used directly.

`src\Bifrost.Aspire.Hosting` (AppHost, namespace `Bifrost.Aspire.Hosting`, net11.0 only):

```csharp
public static class BifrostHostingExtensions
{
    public const string DefaultDatabaseName = "bifrost";
    public static IResourceBuilder<PostgresDatabaseResource> AddBifrostPostgres(this IDistributedApplicationBuilder builder,
        string name, string databaseName = DefaultDatabaseName, IResourceBuilder<ParameterResource>? userName = null,
        IResourceBuilder<ParameterResource>? password = null, int? port = null);   // AddPostgres(...).AddDatabase(name)
    public static IResourceBuilder<SqlServerDatabaseResource> AddBifrostSqlServer(...);   // AddSqlServer(...).AddDatabase(name)
    public static IResourceBuilder<MySqlDatabaseResource> AddBifrostMySql(...);
    public static IResourceBuilder<MySqlDatabaseResource> AddBifrostMariaDb(this IDistributedApplicationBuilder builder,
        string name, string databaseName = DefaultDatabaseName, IResourceBuilder<ParameterResource>? password = null,
        int? port = null, string imageTag = "11.4");   // AddMySql(...).WithImage("mariadb", imageTag)
    public static IResourceBuilder<BifrostSqliteResource> AddBifrostSqlite(this IDistributedApplicationBuilder builder,
        string name, string? databaseFileName = null);  // file under <AppHostDirectory>/bifrost-data
    public static IResourceBuilder<TProject> WithBifrostReference<TProject>(this IResourceBuilder<TProject> project,
        IResourceBuilder<IResourceWithConnectionString> resource, string connectionName)
        where TProject : IResourceWithEnvironment;      // WithReference(resource, connectionName, optional: false)
}

public sealed class BifrostSqliteResource : Resource, IResourceWithConnectionString
{
    public BifrostSqliteResource(string name, string databasePath);
    public string DatabasePath { get; }
    public ReferenceExpression ConnectionStringExpression => ReferenceExpression.Create($"Data Source={DatabasePath}");
    public string ConnectionStringEnvironmentVariable => $"ConnectionStrings__{Name}";
    public override string ResourceTypeDisplayName => "Bifrost SQLite";
    public ValueTask<string?> GetConnectionStringAsync(CancellationToken cancellationToken = default);
}
```

`DefaultDatabaseName` is `bifrost` and the service-side connection name defaults to `bifrost` as well, so
`builder.AddBifrostPostgres("postgres")` in the AppHost and `builder.AddBifrostPostgres("bifrost")` in the
service line up with no configuration file. The DDL is run by the **service** (`EnsureSchemaOnStartup`),
never by the AppHost: the AppHost only provisions server + database, keeping dialect-driven DDL in one
place. `ReferenceExpression.Create` needs an interpolated string literal (CS9205), and `WithReference`
requires the `IResourceWithEnvironment` constraint (CS0314 on `IResource`).

Aspire packages used (17.0.2): `Aspire.Npgsql`, `Aspire.Microsoft.Data.SqlClient`,
`Aspire.Hosting.AppHost`, `Aspire.Hosting.PostgreSQL`, `Aspire.Hosting.SqlServer`,
`Aspire.Hosting.MySql`, plus `OpenTelemetry` and `OpenTelemetry.Extensions.Hosting`.


## 7. Testing module (`src\Bifrost.Testing`, namespace `Bifrost.Testing`)
**Statut : implémenté.** Consommé par `tests\Bifrost.Core.Tests` et `tests\Bifrost.Integration.Tests`
(4 providers exécutés en ≈ 1 min).

Fixtures TUnit (`IBatchFixture` + `IAsyncInitializer` + `IAsyncDisposable`), chacune exposing
`Available` (false = engine absent, test sauté) et `Harness` :

| Fixture | Backend | Variable de connexion externe |
| --- | --- | --- |
| `InMemoryFixture` | harnais mémoire, aucune base | — |
| `SqliteFileFixture` | fichier SQLite temporaire (pools vidés au dispose) | — |
| `PostgresFixture` | conteneur `postgres:17-alpine` | `BIFROST_TEST_POSTGRES` |
| `MssqlFixture` | conteneur `mcr.microsoft.com/mssql/server:2022-latest` | `BIFROST_TEST_MSSQL` |
| `MySqlFixture` | conteneur `mysql:8.4` | `BIFROST_TEST_MYSQL` |
| `MariaDbFixture` | conteneur `mariadb:11.4` | `BIFROST_TEST_MARIADB` |

```csharp
// Consommation d'une fixture (TUnit 1.95) :
[Test]
[ClassDataSource<MariaDbFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel]
public async Task Completes_Persists_And_Skips_On_Replay(MariaDbFixture fixture)
{
    Skip.When(!fixture.Available, "no container engine on this machine");
    var execution = await fixture.Harness.Launcher.RunAsync(job, parameters);
    BatchAssertions.AssertCompleted(execution);
    BatchAssertions.AssertStepCounts(BatchAssertions.Step(execution, "load"), 6, 5);
    BatchAssertions.AssertStepSkipped(BatchAssertions.Step(replay, "load"));
}
```

`BatchHarness` (`BatchHarness.cs`) construit le conteneur DI complet (`IServiceCollection Services`,
enregistrement via `RegisterBifrost`, schéma isolé `BatchTestSchema.Name = "bifrost_test"`) :
- `BatchHarness.InMemory(configure?)` : harnais mémoire des tests unitaires.
- `BatchHarness.Relational<TRegistrar>(connectionString, schema)` : harnais relationnel sur le registrar
  du provider (`PostgresRelationalRegistrar`, `MySqlRelationalRegistrar`, `SqlServerRelationalRegistrar`, `MariaDbRelationalRegistrar`,
  `SqliteRelationalRegistrar`), avec `EnsureSchemaAsync()`.

`BatchAssertions` (`BatchAssertions.cs`) : `AssertCompleted(JobExecution)`, `AssertFailed(JobExecution)`,
`AssertStepCounts(StepExecution, readCount, writeCount)`, `AssertStepSkipped(StepExecution)`,
`Step(JobExecution, stepName)`.

`ContainerEngine` (`ContainerEngine.cs`) : détecte podman/docker (PATH, puis chemins d'installation),
**sans redirection de stdout/stderr** (les tuyaux nommés sont bloqués sous le sandbox Windows ; `stdio:
inherit` garde le code de sortie lisible), et expose `IsAvailable` + `SkipWhenUnavailable(reason)`
(→ `Skip.When`).

**Réalité Podman (vérifiée sur la machine de dev) :**
- Le npipe `\\.\pipe\docker_engine` est créé par `podman machine start` (API forwarding) : c'est
  l'endpoint Testcontainers. `DOCKER_HOST` n'est pas nécessaire.
- Sans engine joignable, les fixtures conteneurisées restent `Available=false` et les tests se sautent ;
  en fallback, définir `BIFROST_TEST_*` sur une base déjà démarrée (`podman run ...`) — la fixture
  utilise cette connexion et prépare le schéma.
- `mariadb:11.4` n'a plus de binaire `mysqladmin` (symlinks `mysql*` supprimés dans MariaDB 11) :
  utiliser le module `Testcontainers.MariaDb` (`MariaDbBuilder`), jamais `MySqlBuilder` sur une image MariaDB.
- SQL Server refuse de démarrer sous 2 Go : la VM WSL doit être à ≥ 4 Go (`.wslconfig`), sinon
  `sqlservr` quitte avec le code 1.
- `Microsoft.Data.SqlClient` lève `NotSupportedException` en mode invariant : ne pas activer
  `InvariantGlobalization` dans les projets qui ouvrent des connexions SqlClient (les tests unitaires
  sans SqlClient l'activent).

## 8. Test conventions (TUnit + MTP)

- Test projects : `IsTestingPlatformApplication=true`, `OutputType=Exe`, packages `TUnit` +
  `Microsoft.Testing.Platform.MSBuild`. Exécution : `dotnet test` (SDK 11) ou l'exe directement
  (`artifacts\bin\<projet>\debug\<projet>.exe`).
- Style d'attributs : `[Test]`, `[ClassDataSource<TFixture>(Shared = SharedType.PerTestSession)]`,
  `[NotInParallel]`, `Skip.When(bool, reason)`, `await Assert.That(x).IsEqualTo(y)`,
  `await Assert.That(collection).Contains(item)`.
- Auto-gating : la fixture marque `Available=false` quand l'engine est absent (le test se saute), donc
  les runs sans Podman passent. `[NotInParallel]` protège les sinks statiques partagés et les listeners
  de télémétrie globaux.
- Chaque fixture réinitialise son schéma `bifrost_test` au démarrage ; la suppression du fichier SQLite
  exige `SqliteConnection.ClearAllPools()` avant `File.Delete`.
- CI : `test.yml` lance l'unité sur `windows-latest` et l'intégration sur `ubuntu-latest` avec les
  services `postgres:17` et `mssql/server:2022-latest`, branchés sur `BIFROST_TEST_POSTGRES` /
  `BIFROST_TEST_MSSQL` (même chemin que le fallback local).

## 9. Performance rules (binding for all code)

- Chunk buffer from `ArrayPool<T>`, one per step, disposed at step end.
- Every per-item loop iterates `Span<T>`, never `List<T>`/LINQ in the hot path.
- Flat-file parsing uses `ReadOnlySpan<char>` slices; delimiters via `Span<char>` scanning; no
  `string.Split`, no regex in readers/writers.
- DB writes bind parameters from span slices; statement text is cached per dialect (no per-chunk SQL build).
- `Span` cannot cross async boundaries: async signatures take `ReadOnlyMemory<T>`; local code slices
  via `.Span`.
- No `List<T>` growth per chunk; no `Dictionary` allocation per item; ExecutionContext values are
  serialised with precomputed byte count.
- Struct `Duration`, `StepExecutionId`; counters as `int` with `Interlocked` where shared.
- Target AOT-friendliness in core + Data (source-generated JSON, no reflection).

## 10. Telemetry (first-class)

`src\Bifrost.Telemetry` (namespace `Bifrost.Telemetry`), package `OpenTelemetry.Api` + `OpenTelemetry`.
Core/Data/IO modules use **BCL only** (`ActivitySource`, `Meter`), zero OpenTelemetry dependency.

Instrumentation points (binding names):
- `ActivitySource "Bifrost"` — activities `bifrost.job` (attrs `bifrost.job.name`, `bifrost.job.execution_id`,
  `bifrost.job.parameters`), `bifrost.step` (attrs `bifrost.step.name`, `bifrost.step.execution_id`),
  `bifrost.chunk` (attrs `bifrost.chunk.size`, `bifrost.chunk.items`).
- `Meter "Bifrost"` — instruments: `bifrost.items.read` (long), `bifrost.items.written` (long),
  `bifrost.items.filtered` (long), `bifrost.items.skipped` (long, with `bifrost.skip.phase`),
  `bifrost.chunks.committed` (long), `bifrost.step.duration` (double, milliseconds),
  `bifrost.job.duration` (double, milliseconds).
- `ActivitySource "Bifrost.Data"` — `bifrost.db.execute` (attrs `bifrost.schema`, `bifrost.table`,
  `bifrost.operation`).
- `ActivitySource "Bifrost.Csv"` / `"Bifrost.Excel"` / `"Bifrost.FixedWidth"` for file IO.
- Rule: `Activity` created once per chunk/job, `ActivityStop` recorded, no allocation in the hot item loop
  (activity is only started at chunk/job boundaries, never per item).

```csharp
public static class BifrostTelemetryOptions
{
    public const string ActivitySourceName = "Bifrost";
    public const string MeterName = "Bifrost";
    public const string DataActivitySourceName = "Bifrost.Data";
}
public static class BifrostTelemetryExtensions
{
    // Registers ActivityListener/MeterListener adapters into DI (no OpenTelemetry needed).
    public static IServiceCollection AddBifrostTelemetry(this IServiceCollection services,
        Action<BifrostTelemetryConfiguration>? configure = null);
    // Bridges to OpenTelemetry: adds Bifrost sources to TracerProvider and meters to MeterProvider.
    public static TracerProviderBuilder AddBifrostInstrumentation(this TracerProviderBuilder builder);
    public static MeterProviderBuilder AddBifrostMeters(this MeterProviderBuilder builder);
}
```

## 11. IO modules (CSV, fixed width, Excel)

`src\Bifrost.Csv` (namespace `Bifrost.Csv`), package **Sep** (`Sep` 0.19.0, span-native):
```csharp
public sealed class SepCsvReader<T> : IItemReader<T>
{
    public SepCsvReader(Stream stream, ISepSettings settings, Func<ISepRow, T> mapper,
        CsvReaderOptions? options = null);
    // Reads rows via Sep's ISepCSV (no string allocation), cursor persisted in ExecutionContext.
}
public sealed class SepCsvWriter<T> : IItemWriter<T>
{
    public SepCsvWriter(Stream stream, ISepSettings settings, Action<ISepRow, T> write,
        CsvWriterOptions? options = null);
    // Writes the whole chunk in a single Sep pass.
}
public sealed class CsvReaderOptions { int BufferSize = 64_000; bool HasHeader = true; int SkipLines = 0; Encoding? Encoding = null; }
public sealed class CsvWriterOptions { bool WriteHeader = true; string? Header = null; Encoding? Encoding = null; int BufferSize = 64_000; }
```

`src\Bifrost.FixedWidth` (namespace `Bifrost.FixedWidth`, no external package):
```csharp
public sealed class FixedWidthColumn { int Start; int Length; bool TrimLeading; bool TrimTrailing; bool PadWithZeros; }
public sealed class FixedWidthColumnSet : IReadOnlyList<FixedWidthColumn> { ... }
public sealed class FixedWidthItemReader<T> : IItemReader<T>
{
    public FixedWidthItemReader(Stream stream, FixedWidthColumnSet columns,
        Func<ReadOnlySpan<char>, T> mapper, FixedWidthReaderOptions? options = null);
    // Line sliced by column spans; padding handled as spaces and tabs (tab = padding char).
}
public sealed class FixedWidthItemWriter<T> : IItemWriter<T>
{
    public FixedWidthItemWriter(Stream stream, FixedWidthColumnSet columns,
        Action<Span<char>, T> write, FixedWidthWriterOptions? options = null);
    // Writes the whole chunk to a pooled buffer, single stream write per chunk.
}
public sealed class FixedWidthReaderOptions { int FixedLineWidth; bool TrimSpaces = true; bool TrimTabs = true; Encoding Encoding; int BufferSize = 64_000; }
public sealed class FixedWidthWriterOptions { char PaddingChar = ' '; bool TrimTrailing = true; string NewLine = "\n"; int BufferSize = 64_000; }
```

`src\Bifrost.Excel` (namespace `Bifrost.Excel`), package **MiniExcel** (2.0.1, minimal open-source):
```csharp
public sealed class MiniExcelItemReader<T> : IItemReader<T>
{
    public MiniExcelItemReader(Stream stream, string sheetName, MiniExcelReaderOptions? options = null);
    // Streaming row-by-row via MiniExcel's IEnumerable<Dictionary<string,object?>>, cursor in ExecutionContext.
}
public sealed class MiniExcelItemWriter<T> : IItemWriter<T>
{
    public MiniExcelItemWriter(Stream stream, string sheetName, MiniExcelWriterOptions? options = null);
    // Writes a whole chunk as a sheet pass (MiniExcel.SaveAs over an IEnumerable).
}
public sealed class MiniExcelReaderOptions { bool HasTitle = true; int SkipRows = 0; }
public sealed class MiniExcelWriterOptions { bool CreateSheet = true; bool Overwrite = false; }
```

## 12. Fluent registration (ASP.NET Core, console, worker)

`src\Bifrost.Extensions.DependencyInjection` (namespace `Bifrost.Extensions.DependencyInjection`):

```csharp
public sealed class BifrostBuilder
{
    public BifrostBuilder(IServiceCollection services, IConfiguration? configuration = null);
    public IServiceCollection Services { get; }
    public IConfiguration? Configuration { get; }
    public BatchOptions Options { get; }
    public BifrostBuilder UseInMemory();
    public BifrostBuilder UseRelational(IBifrostRelationalRegistrar registrar, string connectionString, string schemaName = "bifrost");
    public BifrostBuilder UseRegistrar<TRegistrar>(string connectionString, string schemaName = "bifrost");
    public BifrostBuilder UseChunkSize(int chunkSize);
    public BifrostBuilder UseSerializer(IExecutionContextSerializer serializer);
    public BifrostBuilder EnsureSchemaOnStartup(bool enabled = true);
    public BifrostBuilder AddJob<TJob>();
    public BifrostBuilder AddJobWorker<TJob>(string? parameters = null, bool runOnStartup = true);
    public BifrostBuilder AddTelemetry();
    public BifrostBuilder AddTelemetry(IBifrostTelemetryConfigurer configurer);
    public BifrostBuilder AddHealthCheck();
}

public static class BifrostServiceCollectionExtensions
{
    public static IServiceCollection AddBifrost(this IServiceCollection services, Action<BifrostBuilder> configure);
    public static IServiceCollection AddBifrost(this IServiceCollection services, IConfiguration configuration, Action<BifrostBuilder> configure);
    public static string GetBatchConnectionString(this BifrostBuilder builder, string connectionName = "bifrost");
}

public static class BifrostHostExtensions
{
    public static BifrostBuilder AddBifrost(this HostApplicationBuilder host, Action<BifrostBuilder> configure);
    public static IServiceCollection AddBifrostJobWorker<TJob>(this IServiceCollection services, TJob job, string? parameters = null, bool runOnStartup = true);
}

// provider shortcuts, one per provider module (each wires registrar + connection factory)
// namespace Bifrost.Extensions.DependencyInjection : BifrostPostgresBuilderExtensions.UsePostgres(builder, connectionString, schemaName = "bifrost")
// namespace Bifrost.Data.SqlServer                : BifrostSqlServerBuilderExtensions.UseSqlServer(...)
// namespace Bifrost.Data.Sqlite                   : BifrostSqliteBuilderExtensions.UseSqlite(...)
// namespace Bifrost.Data.MySql                    : BifrostMySqlBuilderExtensions.UseMySql(...)
// namespace Bifrost.Data.MariaDb                    : BifrostMariaDbBuilderExtensions.UseMariaDb(...)

// hosted services and probes registered by the fluent builder
public sealed class BifrostSchemaInitializationService : IHostedService   // BatchSchemaInitializer on startup
public sealed class BifrostJobWorker<TJob> : IHostedService              // launches the job, parses parameters
public sealed class BifrostHealthCheck : IHealthCheck                    // probes IJobExplorer
public sealed class BifrostJobRegistry : IJobRegistry                    // jobs registered by AddJob<TJob>
public static class BifrostJobParameters { public static JobParameters Parse(string? text); }  // "k=v k2=v2"
```

Usage (console, ASP.NET Core, Aspire service all go through `AddBifrost`):
`builder.Services.AddBifrost(x => x.UsePostgres(cs).AddJobWorker<MyJob>().AddTelemetry().AddHealthCheck())`,
`host.AddBifrost(x => x.UseSqlite("Data Source=batch.db").AddJob<ImportJob>())`. `BifrostBuilder.Finish()`
is internal, so host extensions must go through `AddBifrost(services, configuration, configure)`.
Usage target (must work for console + ASP.NET Core + Aspire service):
`builder.Services.AddBifrost(x => x.UsePostgres(...).AddJobWorker<MyJob>().AddTelemetry().AddHealthCheck())`
and `host.Services.AddBifrost(x => x.UseSqlite("Data Source=batch.db").AddJob<ImportJob>())`.

## 13. GitHub & CI

- Repo layout: `.github/workflows/build.yml` (restore + build + pack, `windows-latest`),
  `test.yml` (unit tests on `windows-latest`, integration on `ubuntu-latest` with live MSSQL/Postgres
  service containers, env `BIFROST_TEST_MSSQL` / `BIFROST_TEST_POSTGRES`),
  `release.yml` (pack + NuGet publish + GitHub release on `v*` tags).
- `.gitignore` covers `bin/`, `obj/`, `.vs/`, `TestResults/`, `artifacts/`, `*.binlog`.
- `.editorconfig` from `dotnet new editorconfig`, extended with C# style rules (4-space indent,
  `csharp_style_var_when_type_is_apparent = true`, `dotnet_sort_system_directives_first = true`,
  `csharp_style_namespace_declarations = file_scoped`, `prefers_value_type = true`).
- CI must run `dotnet test` through MTP (SDK 11 `dotnet test` on an MTP project).
- Local integration runs target **Podman** on the user's machine (podman npipe, no `DOCKER_HOST`).

## 14. Definition of done

`dotnet build Bifrost.slnx -c Release` clean on net10.0 **and** net11.0; unit tests pass;
integration tests pass against Podman (MSSQL + Postgres) and SQLite in-process; samples build;
`dotnet test` runs through MTP; `dotnet pack` succeeds for the lib projects; telemetry verified by
ActivityListener/MeterListener assertions in tests.


### État vérifié (fin décembre 2026)

- Modules verts sur net10.0 **et** net11.0, 0 avertissement : `Bifrost`, `Bifrost.Data`,
  `Bifrost.Data.{SqlServer,Postgres,Sqlite,MySql,MariaDb}`, `Bifrost.Extensions.DependencyInjection`,
  `Bifrost.Telemetry`, `Bifrost.Csv`, `Bifrost.Excel`, `Bifrost.FixedWidth`, `Bifrost.Aspire`,
  `Bifrost.Aspire.Hosting` (net11.0 seul).
- Sémantique de redémarrage vérifiée en exécution sur SQLite : mêmes `JobParameters` → même
  `JobInstance` (2 instances après 3 lancements), step dont la dernière exécution sur la **même instance
  de job** est `Completed` → `Skipped` (2ᵉ passage `written=0`), paramètre neuf → nouvelle exécution.
- Télémétrie : `MeterListener` observe compteurs et histogrammes de `Meter "Bifrost"` pendant un run
  complet, et sur un run 100 % skip (`items.read=0`, `chunks.committed=0`). **Point ouvert** : la capture
  `ActivityListener` des activités Bifrost doit écouter `ActivityStopped`, car `CreateActivity` ne
  déclenche **pas** `ActivityStarted` (seul `StartActivity` le fait) : les assertions de tests utilisent
  `ActivityStopped`.
- Santé : `HealthCheckService.CheckHealthAsync` → entrée `"bifrost"` `Healthy` après démarrage de l'hôte.
- Restant : harnais `Bifrost.Testing`, tests TUnit MTP (unitaires + intégration sur les 4 fournisseurs),
  re-validation Postgres / SqlServer / MariaDB, samples, `dotnet pack`.
## 11b. FixedWidth API (as compiled — canonical, overrides the sketch in section 11)


Generic delegates cannot take `Span<T>`/`ReadOnlySpan<T>` type arguments (CS0306), so the module uses
dedicated delegate types. Implemented signatures (net10.0 + net11.0, 0 warning):

```csharp
public sealed class FixedWidthColumn
{
    public FixedWidthColumn(int start, int length, bool trimLeading = true, bool trimTrailing = true, bool padWithZeros = false);
    public int Start { get; }  public int Length { get; }  public int End => Start + Length;
    public bool TrimLeading { get; }  public bool TrimTrailing { get; }  public bool PadWithZeros { get; }
}
public sealed class FixedWidthColumnSet : IReadOnlyList<FixedWidthColumn>
{
    public FixedWidthColumnSet(IReadOnlyList<FixedWidthColumn> columns);   // ordered, non-overlapping
    public int TotalWidth { get; }   // max End
    public FixedWidthColumn this[int index] { get; }
}
public readonly struct FixedWidthLine   // one sliced line, no copy
{
    public FixedWidthLine(char[] line, int start, int length, FixedWidthColumnSet columns, bool trimSpaces, bool trimTabs);
    public int FieldCount { get; }
    public ReadOnlySpan<char> Raw { get; }
    public ReadOnlySpan<char> GetField(int index);
    public string GetString(int index);
}
public delegate T FixedWidthLineMapper<T>(ReadOnlySpan<char> line);
public delegate void FixedWidthLineWriter<T>(Span<char> line, T item);

public sealed class FixedWidthItemReader<T> : IItemReader<T>, IDisposable
{
    public const string CursorKey = "batch.fixedwidth.reader.lines";
    public FixedWidthItemReader(Stream stream, FixedWidthColumnSet columns, Func<FixedWidthLine, T> mapper, FixedWidthReaderOptions? options = null);
    public FixedWidthItemReader(Stream stream, FixedWidthColumnSet columns, FixedWidthLineMapper<T> mapper, FixedWidthReaderOptions? options = null);
    public long Lines { get; }
    public ValueTask<T?> ReadAsync(CancellationToken cancellationToken);
    public void Save(ExecutionContext context);    // CursorKey = lines consumed
    public void Restore(ExecutionContext context);
}
public sealed class FixedWidthItemWriter<T> : IItemWriter<T>, IDisposable
{
    public FixedWidthItemWriter(Stream stream, FixedWidthColumnSet columns, FixedWidthLineWriter<T> write, FixedWidthWriterOptions? options = null);
    public ValueTask WriteAsync(ReadOnlyMemory<T> items, CancellationToken cancellationToken);
}
public sealed class FixedWidthReaderOptions { int FixedLineWidth; bool TrimSpaces = true; bool TrimTabs = true; int SkipLines; Encoding Encoding; int BufferSize = 64_000; }
public sealed class FixedWidthWriterOptions { char PaddingChar = ' '; bool TrimTrailing = true; string NewLine = "\n"; string? Header; Encoding Encoding; int BufferSize = 64_000; }
```

Padding characters are spaces **and** tabs; `PadWithZeros` columns pad with `'0'`.

## 11c. CSV et Excel API (as compiled — canonical, overrides the sketch in section 11)

`src\Bifrost.Csv` on **Sep** 0.19.0 (span-native: no `string.Split`, no regex, no per-item `string`):

```csharp
public sealed class CsvSpec { char Separator = ','; CultureInfo Culture = InvariantCulture; }
public readonly ref struct CsvRow
{
    public int ColCount { get; }  public int LineNumberFrom { get; }
    public ReadOnlySpan<char> this[int index] { get; }
    public string GetString(int index);
    public T Parse<T>(int index) where T : ISpanParsable<T>;
    public bool TryParse<T>(int index, out T value) where T : ISpanParsable<T>;
}
public readonly ref struct CsvWriterRow
{
    public void Set(int index, ReadOnlySpan<char> value);
    public void Set(int index, string value);
    public void Format<T>(int index, T value) where T : ISpanFormattable;
    public void Format<T>(int index, T value, string format) where T : ISpanFormattable;
}
public delegate T CsvRowFunc<T>(CsvRow row);
public delegate void CsvRowAction<T>(CsvWriterRow row, T item);

public sealed class SepCsvReader<T> : IItemReader<T>, IAsyncDisposable
{
    public const string LineCursorKey = "batch.reader.csv.line";
    public SepCsvReader(Stream stream, CsvSpec spec, CsvRowFunc<T> mapper, CsvReaderOptions? options = null);
    public long LinesRead { get; }
    public ValueTask<T?> ReadAsync(CancellationToken cancellationToken);
    public void Save(ExecutionContext context);  public void Restore(ExecutionContext context);
}
public sealed class SepCsvWriter<T> : IItemWriter<T>, IAsyncDisposable
{
    public SepCsvWriter(Stream stream, CsvSpec spec, CsvRowAction<T> write, CsvWriterOptions? options = null);
    public ValueTask WriteAsync(ReadOnlyMemory<T> items, CancellationToken cancellationToken);
}
public sealed class CsvReaderOptions { int BufferSize = 64_000; bool HasHeader = true; int SkipLines; Encoding? Encoding; }
public sealed class CsvWriterOptions { bool WriteHeader = true; string? Header; Encoding? Encoding; int BufferSize = 64_000; }
```

`src\Bifrost.Excel` on **MiniExcel** 2.0.1:

```csharp
public sealed class MiniExcelItemReader<T> : IItemReader<T>, IAsyncDisposable
{
    public const string RowCursorKey = "batch.reader.excel.row";
    public MiniExcelItemReader(Stream stream, string sheetName, Func<IDictionary<string, object?>, T> mapper, MiniExcelReaderOptions? options = null);
    public long RowsRead { get; }
    public ValueTask<T?> ReadAsync(CancellationToken cancellationToken);
    public void Save(ExecutionContext context);  public void Restore(ExecutionContext context);
}
public sealed class MiniExcelItemWriter<T> : IItemWriter<T>, IAsyncDisposable
{
    public MiniExcelItemWriter(Stream stream, string sheetName, MiniExcelWriterOptions? options = null);
    public ValueTask WriteAsync(ReadOnlyMemory<T> items, CancellationToken cancellationToken);
}
public sealed class MiniExcelReaderOptions { bool HasTitle = true; int SkipRows; }
public sealed class MiniExcelWriterOptions { bool CreateSheet = true; bool Overwrite; bool WriteHeader = true; }
```

Cursor keys `batch.reader.csv.line`, `batch.reader.excel.row`, `batch.fixedwidth.reader.lines` are
persisted in `ExecutionContext`, so a reader resumes at the last committed line/row on restart.

