# ASP.NET Core dashboard

`Bifrost.Dashboard` is a reusable Razor Class Library that provides a read-only Fluent UI Blazor
dashboard at `/bifrost`. It shows registered job definitions, instance totals, and a paginated list
of the latest persisted execution for each job instance, newest instances first. Rows include the
job name, instance ID, execution ID, status, exit code, start time, and step count. Each job shows
ten instances per page by default. A status donut summarizes the same recent executions. The
line chart shows every persisted execution grouped by UTC start date and status. Sort a job's full
instance history by instance ID, execution ID, status, exit code, start time, or step count by
selecting the corresponding grid header. The dashboard refreshes automatically every 30 seconds by
default; the header checkbox pauses or resumes automatic refresh. It does not start, stop, or restart
jobs.

## Install and register

Add the dashboard package and a Bifrost repository/provider package to the ASP.NET Core application:

```xml
<PackageReference Include="Bifrost.Dashboard" Version="1.0.0" />
<PackageReference Include="Bifrost.Extensions.DependencyInjection" Version="1.0.0" />
<PackageReference Include="Bifrost.Data.Sqlite" Version="1.0.0" />
```

Register Bifrost and the dashboard services. Use a relational repository when the dashboard should
show history that survives process restarts:

```csharp
builder.Services.AddBifrost(options => options
    .UseRelational(
        new SqliteRelationalRegistrar(),
        builder.Configuration.GetConnectionString("bifrost")!,
        schemaName: "bifrost")
    .AddJob<ImportJob>());

builder.Services.AddBifrostDashboard();
builder.Services.AddAuthentication(/* configure the host's authentication scheme */);
builder.Services.AddAuthorization();
```

The host remains responsible for authentication, authorization policies, and middleware:

```csharp
app.UseAuthentication();
app.UseAuthorization();
```

The dashboard route carries `[Authorize]` metadata and uses the host's configured authorization.
Unauthenticated requests are handled by the host's authentication scheme and login path. The
dashboard package does not create users, credentials, or authorization policies.

## Discover the dashboard route

Include the dashboard assembly in both the endpoint route table and the Blazor router:

```csharp
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(typeof(BifrostDashboard).Assembly);
```

```razor
<Router AppAssembly="typeof(Program).Assembly"
        AdditionalAssemblies="new[] { typeof(BifrostDashboard).Assembly }">
    <Found Context="routeData">
        <AuthorizeRouteView RouteData="routeData" />
    </Found>
</Router>
```

Register Fluent UI with `AddBifrostDashboard()`. The host's root document must also include the
Fluent UI module script:

```html
<script src="_content/Microsoft.FluentUI.AspNetCore.Components/Microsoft.FluentUI.AspNetCore.Components.lib.module.js"
        type="module" async></script>
```

The `samples/Bifrost.Sample.AspNetCore` project contains a complete SQLite-backed host and dashboard
setup.

## Data scope

`IJobExplorer` exposes history by job name, while `IJobRegistry` supplies the names registered in the
current host. The dashboard therefore lists currently registered jobs and does not discover
historical job names whose definitions are no longer registered. The dashboard loads each
registered job's instances for its summary charts and grid; each grid paginates and sorts that
job's full instance history, displaying the newest execution and step count for each. Detailed
execution and step data remains available through `IJobExplorer`.

The dashboard is read-only. Add separate, explicitly authorized host endpoints or UI if an
application needs operational actions such as starting or stopping jobs.

Use the job filter to search registered jobs by name; matching is case-insensitive. The summary
cards continue to describe all registered jobs and recent executions while the visible job cards
are filtered. Use the theme switch in the dashboard header to change between light and dark
Nord-inspired color palettes. The status chart reflects the latest execution for up to ten recent
instances per registered job, newest first; the line chart reflects the full persisted execution
history, including retries. Automatic and manual refresh preserve each job's current grid page and
display an error banner if job history cannot be loaded.

## Run the sample

From the repository root:

```powershell
dotnet run --project samples\Bifrost.Sample.AspNetCore\Bifrost.Sample.AspNetCore.csproj --framework net11.0
```

The sample creates a local SQLite database under `App_Data`, runs two completed demonstration
instances and a failing demonstration job, and starts a long-running job in the background so the
dashboard shows all three statuses and the grid can demonstrate sorting. The running sample
execution is stopped cleanly when the host shuts down.
In Development, visit `/dev-login` to establish a local sample cookie and open `/bifrost`. That
endpoint is a development convenience only; replace it with the application's real authentication
provider before deployment.

## Run the browser test

The Playwright end-to-end test signs in through the development endpoint, checks the completed,
failed, and running sample jobs, theme-aware chart text, scrolling, grid sorting and pagination,
refresh controls, Nord colors, and job filtering:

```powershell
Push-Location tests\Bifrost.Dashboard.Playwright
npm ci
npx playwright install chromium
npm test
Pop-Location
```
