# Bifrost

**Restartable, chunk-oriented batch processing for .NET.**

Bifrost brings the job, step, checkpoint, and execution-metadata model of Spring Batch to .NET. It is
designed for long-running data workloads that need bounded-memory processing, restartability, and
observable execution.

## What Bifrost provides

- Jobs composed from sequential steps or controlled flows.
- Chunk-oriented readers, processors, and writers.
- Persistent job and step metadata for restartable executions.
- Retry and skip policies with lifecycle listeners.
- In-memory and relational repositories.
- SQL Server, PostgreSQL, SQLite, MySQL, and MariaDB support.
- CSV, Excel, and fixed-width file adapters.
- OpenTelemetry integration and .NET Aspire integration.
- A read-only Fluent UI Blazor dashboard for ASP.NET Core hosts.

## Get started

1. [Install the Bifrost packages](getting-started/installation.md).
2. [Configure a host and register a job](getting-started/first-job.md).
3. Learn how [jobs and steps](concepts/jobs-and-steps.md), [chunks](concepts/chunk-processing.md), and
   [restartability](concepts/restartability.md) work.

## Explore

| If you want to… | Read |
|---|---|
| Choose packages and a database provider | [Package map](reference/packages.md) |
| Set up relational metadata storage | [Persistence](guides/persistence.md) |
| Configure retry and skip behavior | [Retry and skip](guides/retry-and-skip.md) |
| Export traces and metrics | [Telemetry](guides/telemetry.md) |
| View persisted job executions in a Blazor app | [Dashboard](guides/dashboard.md) |
| Run a complete example application | [Samples](guides/samples.md) |
| Run Bifrost in an Aspire application | [Aspire](guides/aspire.md) |
| Read and write common file formats | [File formats](guides/file-formats.md) |
| Write Bifrost tests | [Testing](guides/testing.md) |

## Compatibility

The repository currently targets `net10.0` and `net11.0` and pins the .NET SDK in `global.json`.
Check the SDK and package versions in the repository before choosing a release for your application.
