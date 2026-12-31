# Package reference

Bifrost is divided into projects/packages by capability:

| Package | Responsibility |
|---|---|
| `Bifrost` | Core contracts and execution engine: jobs, steps, flows, chunk processing, retry/skip, listeners, and in-memory repository |
| `Bifrost.Data` | Relational repository/explorer, dialect abstraction, metadata schema, and JSON context serialization |
| `Bifrost.Data.SqlServer` | SQL Server provider and schema registration |
| `Bifrost.Data.Postgres` | PostgreSQL provider and schema registration |
| `Bifrost.Data.Sqlite` | SQLite provider and schema registration |
| `Bifrost.Data.MariaDb` | MariaDB provider and schema registration |
| `Bifrost.Data.MySql` | MySQL provider and schema registration |
| `Bifrost.Extensions.DependencyInjection` | Host builder and service-registration extensions |
| `Bifrost.Csv` | CSV readers and writers |
| `Bifrost.Excel` | Excel (`.xlsx`) readers and writers |
| `Bifrost.FixedWidth` | Fixed-width file adapters |
| `Bifrost.Telemetry` | OpenTelemetry integration over BCL tracing and metrics |
| `Bifrost.Dashboard` | Read-only Fluent UI Blazor dashboard for persisted job executions |
| `Bifrost.Aspire` | Aspire service-side integration |
| `Bifrost.Aspire.Hosting` | Aspire AppHost resources and references |
| `Bifrost.Testing` | TUnit testing harnesses, fixtures, and assertions |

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

- A simple hosted application needs the DI package and either `Bifrost` or one relational provider
  registration path.
- Add `Bifrost.Data` and the chosen relational provider when relational metadata is required.
- Add a file adapter package to read or write its format.
- Add `Bifrost.Telemetry` when exporting Bifrost activities and metrics.
- Add `Bifrost.Dashboard` to display registered jobs and recent execution history in an ASP.NET Core Blazor host.
- Add the Aspire packages only to the corresponding Aspire service or AppHost project.
- Add `Bifrost.Testing` to test projects rather than production applications.

Package versions are centrally managed in this repository. Keep related Bifrost packages on the same
release version in consuming applications.
