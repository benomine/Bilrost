# Samples

The repository includes runnable examples for a hosted worker, .NET Aspire, and an ASP.NET Core
dashboard. Run commands from the repository root.

## Hosted worker

```powershell
dotnet run --project samples\Bifrost.Sample.Worker\Bifrost.Sample.Worker.csproj
```

The worker stores execution metadata in a local SQLite database under its build output directory,
creates the schema at startup, and launches one demonstration job. The job normalizes a few sample
records and writes them to the console. The host remains running until stopped with `Ctrl+C`.

## .NET Aspire

```powershell
dotnet run --project samples\Bifrost.Sample.Aspire\Bifrost.Sample.Aspire.AppHost\Bifrost.Sample.Aspire.AppHost.csproj
```

This AppHost starts PostgreSQL and a Bifrost worker service. The service receives the database
connection through Aspire, initializes Bifrost's schema, and launches a demonstration job. A
container runtime such as Docker Desktop must be running.

## ASP.NET Core dashboard

```powershell
dotnet run --project samples\Bifrost.Sample.AspNetCore\Bifrost.Sample.AspNetCore.csproj --framework net11.0
```

In Development, visit `/dev-login` to sign in to the local demonstration and then open `/bifrost`.
The sample uses SQLite and includes a development-only cookie sign-in endpoint; replace it with the
host application's authentication before deployment. Its SQLite file defaults to `App_Data` under
the content root; set `BIFROST_SAMPLE_DATA_DIRECTORY` to store it elsewhere. The launch profile
enables Development and listens on `https://localhost:5001` and `http://localhost:5000`; HTTP
redirects to HTTPS. See the
[dashboard guide](dashboard.md) for host authorization and component setup.
