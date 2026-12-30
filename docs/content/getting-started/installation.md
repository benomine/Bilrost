# Installation

## Requirements

Bifrost currently targets .NET 10 and .NET 11. Use an SDK compatible with the repository's
`global.json` when building from source. Relational providers also require the corresponding database
server or an accessible database connection string.

## Choose the packages

Bifrost is split into packages by capability. A typical hosted application starts with
`Bifrost.Extensions.DependencyInjection` and one persistence provider. Add other packages only for
the features you use; see the full [package map](../reference/packages.md).

For example, after selecting a released version, add the DI and PostgreSQL packages:

```powershell
dotnet add package Bifrost.Extensions.DependencyInjection --version <release-version>
dotnet add package Bifrost.Data.Postgres --version <release-version>
```

Replace `<release-version>` with the Bifrost version you intend to use. Keep Bifrost package versions
aligned. The repository's package version declarations are centralized in `Directory.Packages.props`;
they are not a promise that a particular version is available on NuGet.

For local development in this repository, reference the relevant projects under `src` instead of
installing a package version.

## Minimal host registration

The following is the registration pattern for a worker, console host, or ASP.NET Core application:

```csharp
using Bifrost.Extensions.DependencyInjection;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddBifrost(options => options
    .UsePostgres(
        builder.Configuration.GetConnectionString("batch"),
        schemaName: "bifrost")
    .EnsureSchemaOnStartup()
    .UseChunkSize(500)
    .AddJob<ImportJob>());

var host = builder.Build();
await host.RunAsync();
```

Configure the `batch` connection string in the host's normal .NET configuration sources. Register
`AddJobWorker<ImportJob>(parameters: "...")` when the host should launch that job as a hosted worker.
See [your first job](first-job.md) for a job and step example.

For a quick local experiment or tests, use the in-memory repository instead of a database:

```csharp
builder.Services.AddBifrost(options => options
    .UseInMemory()
    .AddJob<ImportJob>());
```

The in-memory repository does not persist metadata across process restarts. Use a relational
repository when execution state must survive a process restart.
