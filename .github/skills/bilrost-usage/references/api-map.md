# Bifrost API and package map

Use this as a navigation aid, not as a substitute for checking the current declarations.

## Core flow

- `IJob` represents a named job and exposes its steps.
- `IStep` represents a named execution unit.
- Chunk processing uses `IItemReader<TIn>`, optional
  `IItemProcessor<TIn, TOut>`, and `IItemWriter<TOut>`.
- `Batch.Step<TIn, TOut>(name)` creates a fluent step builder. The builder configures chunk size,
  reader, processor, writer, listeners, retry, and skip; confirm the current `Build` signature in
  `src/Bifrost/Builders.cs`.
- `Batch.Job(name)` builds jobs from steps or a flow.
- `Batch.Flow(id)` supports sequential steps and the flow controls implemented by `FlowBuilder`.
- `IJobRepository` stores execution state; `IJobExplorer` reads execution metadata.

## Host and provider packages

| Package | Main use |
|---|---|
| `Bifrost` | Runtime contracts and job/step execution |
| `Bifrost.Extensions.DependencyInjection` | Host registration and worker integration |
| `Bifrost.Data` | Relational repository and schema |
| `Bifrost.Data.SqlServer` | SQL Server provider |
| `Bifrost.Data.Postgres` | PostgreSQL provider |
| `Bifrost.Data.Sqlite` | SQLite provider |
| `Bifrost.Data.MySql` | MySQL/MariaDB provider |
| `Bifrost.Aspire` | Aspire service-side integration |
| `Bifrost.Aspire.Hosting` | Aspire AppHost resources |
| `Bifrost.Telemetry` | OpenTelemetry integration |
| `Bifrost.Csv` | CSV adapters |
| `Bifrost.Excel` | `.xlsx` adapters |
| `Bifrost.FixedWidth` | Fixed-width adapters |
| `Bifrost.Testing` | TUnit fixtures, harnesses, and assertions |

For exact registration methods and database behavior, see `docs/content/reference/packages.md`,
`docs/content/guides/persistence.md`, and `docs/content/guides/aspire.md`.

## Repository verification

The test projects use TUnit and Microsoft Testing Platform:

```powershell
dotnet test tests/Bifrost.Core.Tests/Bifrost.Core.Tests.csproj -c Release
dotnet test tests/Bifrost.Integration.Tests/Bifrost.Integration.Tests.csproj -c Release
```

Integration tests may need a container engine. Check the specific fixture and current workflow before
assuming every integration test can run in a container-free environment.
