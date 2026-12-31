# Bilrost API and package map

Use this as a navigation aid, not as a substitute for checking the current declarations.

## Core flow

- `IJob` represents a named job and exposes its steps.
- `IStep` represents a named execution unit.
- Chunk processing uses `IItemReader<TIn>`, optional
  `IItemProcessor<TIn, TOut>`, and `IItemWriter<TOut>`.
- `Batch.Step<TIn, TOut>(name)` creates a fluent step builder. The builder configures chunk size,
  reader, processor, writer, listeners, retry, and skip; confirm the current `Build` signature in
  `src/Bilrost/Builders.cs`.
- `Batch.Job(name)` builds jobs from steps or a flow.
- `Batch.Flow(id)` supports sequential steps and the flow controls implemented by `FlowBuilder`.
- `IJobRepository` stores execution state; `IJobExplorer` reads execution metadata.

## Host and provider packages

| Package | Main use |
|---|---|
| `Bilrost` | Runtime contracts and job/step execution |
| `Bilrost.Extensions.DependencyInjection` | Host registration and worker integration |
| `Bilrost.Data` | Relational repository and schema |
| `Bilrost.Data.SqlServer` | SQL Server provider |
| `Bilrost.Data.Postgres` | PostgreSQL provider |
| `Bilrost.Data.Sqlite` | SQLite provider |
| `Bilrost.Data.MySql` | MySQL/MariaDB provider |
| `Bilrost.Aspire` | Aspire service-side integration |
| `Bilrost.Aspire.Hosting` | Aspire AppHost resources |
| `Bilrost.Telemetry` | OpenTelemetry integration |
| `Bilrost.Csv` | CSV adapters |
| `Bilrost.Excel` | `.xlsx` adapters |
| `Bilrost.FixedWidth` | Fixed-width adapters |
| `Bilrost.Testing` | TUnit fixtures, harnesses, and assertions |

For exact registration methods and database behavior, see `docs/content/reference/packages.md`,
`docs/content/guides/persistence.md`, and `docs/content/guides/aspire.md`.

## Repository verification

The test projects use TUnit and Microsoft Testing Platform:

```powershell
dotnet test tests/Bilrost.Core.Tests/Bilrost.Core.Tests.csproj -c Release
dotnet test tests/Bilrost.Integration.Tests/Bilrost.Integration.Tests.csproj -c Release
```

Integration tests may need a container engine. Check the specific fixture and current workflow before
assuming every integration test can run in a container-free environment.
