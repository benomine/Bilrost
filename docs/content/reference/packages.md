# Package reference

Bilrost is divided into projects/packages by capability:

| Package | Responsibility |
|---|---|
| `Bilrost` | Core contracts and execution engine: jobs, steps, flows, chunk processing, retry/skip, listeners, and in-memory repository |
| `Bilrost.Data` | Relational repository/explorer, dialect abstraction, metadata schema, and JSON context serialization |
| `Bilrost.Data.SqlServer` | SQL Server provider and schema registration |
| `Bilrost.Data.Postgres` | PostgreSQL provider and schema registration |
| `Bilrost.Data.Sqlite` | SQLite provider and schema registration |
| `Bilrost.Data.MariaDb` | MariaDB provider and schema registration |
| `Bilrost.Data.MySql` | MySQL provider and schema registration |
| `Bilrost.Extensions.DependencyInjection` | Host builder and service-registration extensions |
| `Bilrost.Csv` | CSV readers and writers |
| `Bilrost.Excel` | Excel (`.xlsx`) readers and writers |
| `Bilrost.FixedWidth` | Fixed-width file adapters |
| `Bilrost.Mapping` | The `[Field]` attribute describing a record field once: position, width, format, column, and database type |
| `Bilrost.Csv.SourceGenerators` | Analyzer package emitting the CSV row mapper and reader factory from `[Field]` |
| `Bilrost.FixedWidth.SourceGenerators` | Analyzer package emitting the fixed-width column set, mapper, writer, and factories from `[Field]` |
| `Bilrost.Excel.SourceGenerators` | Analyzer package emitting the Excel row mapper and reader factory from `[Field]` |
| `Bilrost.Data.SourceGenerators` | Analyzer package emitting the database parameter array, value binder, writer factories, table columns, and the INSERT, UPDATE, DELETE, and SELECT statements from `[Field]`, `[KeyField]`, and `[Table]` |
| `Bilrost.Telemetry` | OpenTelemetry integration over BCL tracing and metrics |
| `Bilrost.Dashboard` | Read-only Fluent UI Blazor dashboard for persisted job executions |
| `Bilrost.Aspire` | Aspire service-side integration |
| `Bilrost.Aspire.Hosting` | Aspire AppHost resources and references |
| `Bilrost.Testing` | TUnit testing harnesses, fixtures, and assertions |

## Database providers

| Provider | Notes |
|---|---|
| SQL Server | Uses a database schema and native sequences |
| PostgreSQL | Uses a database schema and native sequences |
| SQLite | Stores metadata in a SQLite file; uses a sequence-emulation table |
| MySQL | Uses table prefixes and provider-specific identity allocation |
| MariaDB | Uses the MySQL provider integration and corresponding Aspire helpers |

SQLite configures WAL mode, a busy timeout, and foreign-key enforcement. MySQL/MariaDB use
provider-specific types and `utf8mb4`. Timestamps are represented using provider-appropriate SQL
types and read back as UTC instants.

## Choosing a minimum set

- A simple hosted application needs the DI package and either `Bilrost` or one relational provider
  registration path.
- Add `Bilrost.Data` and the chosen relational provider when relational metadata is required.
- Add a file adapter package to read or write its format.
- Add `Bilrost.Telemetry` when exporting Bilrost activities and metrics.
- Add `Bilrost.Dashboard` to display registered jobs and recent execution history in an ASP.NET Core Blazor host.
- Add the Aspire packages only to the corresponding Aspire service or AppHost project.
- Add `Bilrost.Testing` to test projects rather than production applications.

Package versions are centrally managed in this repository. Keep related Bilrost packages on the same
release version in consuming applications.
