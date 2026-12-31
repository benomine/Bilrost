# Architecture reference

## Runtime model

The core defines the job, step, reader, processor, writer, repository, launcher, and listener
contracts. The engine executes jobs and chunk-oriented steps; the repository records execution state.
The host integration registers these components with .NET dependency injection.

```text
Host / worker
    └── Job launcher
          └── Job
                ├── Step or flow
                │     └── Reader → Processor → Writer
                └── Repository
                      ├── In-memory
                      └── Relational metadata store
```

The relational layer separates SQL dialects and connection factories from repository behavior. Each
provider package supplies its dialect, connection handling, registration, and schema initialization.

## Main contracts

| Contract | Purpose |
|---|---|
| `IJob` | Defines a named job and its steps |
| `IStep` | Executes a named unit of job work |
| `IItemReader<T>` | Produces input items |
| `IItemProcessor<TIn, TOut>` | Transforms or filters an item |
| `IItemWriter<T>` | Writes a set of output items |
| `IJobRepository` | Persists execution state |
| `IJobExplorer` | Reads job and step execution metadata |
| `IJobLauncher` | Starts a job execution |
| `IJobOperator` | Operates on registered jobs and executions |
| `ExecutionContext` | Holds restart state for a job or step |

## Project layout

| Project | Role |
|---|---|
| `src\Bilrost` | Core runtime and contracts |
| `src\Bilrost.Extensions.DependencyInjection` | Host integration |
| `src\Bilrost.Data` | Relational repository and schema model |
| `src\Bilrost.Data.SqlServer` | SQL Server provider |
| `src\Bilrost.Data.Postgres` | PostgreSQL provider |
| `src\Bilrost.Data.Sqlite` | SQLite provider |
| `src\Bilrost.Data.MySql` | MySQL/MariaDB provider |
| `src\Bilrost.Telemetry` | Telemetry integration |
| `src\Bilrost.Aspire` | Aspire service integration |
| `src\Bilrost.Aspire.Hosting` | Aspire AppHost integration |
| `src\Bilrost.Csv`, `src\Bilrost.Excel`, `src\Bilrost.FixedWidth` | File adapters |
| `src\Bilrost.Testing` | Testing utilities |

The `samples` directory contains worker and Aspire examples. The `tests` directory contains core and
integration test projects. `ARCHITECTURE.md` at the repository root describes the internal contract
and schema details for contributors.
