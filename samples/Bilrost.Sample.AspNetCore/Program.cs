using System.Security.Claims;

using Bilrost;
using Bilrost.Dashboard;
using Bilrost.Data;
using Bilrost.Data.Sqlite;
using Bilrost.Extensions.DependencyInjection;
using Bilrost.Sample.AspNetCore;
using Bilrost.Sample.AspNetCore.Components;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

var builder = WebApplication.CreateBuilder(args);
string dataDirectory = builder.Configuration["BILROST_SAMPLE_DATA_DIRECTORY"]
    ?? Path.Combine(builder.Environment.ContentRootPath, "App_Data");
Directory.CreateDirectory(dataDirectory);
string connectionString = $"Data Source={Path.Combine(dataDirectory, "bilrost.db")}";

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddHttpClient();
builder.Services.AddBilrostDashboard();
builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options => options.LoginPath = "/dev-login");
builder.Services.AddBilrost(options => options
    .UseRelational(new SqliteRelationalRegistrar(), connectionString, schemaName: "bilrost")
    .AddJob<DashboardDemoJob>()
    .AddJob<DashboardFailingJob>()
    .AddJob<DashboardRunningJob>());
builder.Services.AddHostedService<DashboardRunningExecutionService>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapGet("/dev-login", async (HttpContext context) =>
    {
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, "local-demo-user")],
            CookieAuthenticationDefaults.AuthenticationScheme);
        await context.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity));
        return Results.Redirect("/bilrost");
    }).AllowAnonymous();
}

await app.Services
    .GetRequiredService<BilrostSchemaInitializer>()
    .EnsureSchemaAsync(CancellationToken.None);

long demoRunId = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
for (int run = 0; run < 2; run++)
{
    await app.Services
        .GetRequiredService<IJobOperator>()
        .StartAsync(
            "dashboard-demo",
            new JobParametersBuilder()
                .AddLong("run.id", demoRunId + run)
                .ToJobParameters(),
            CancellationToken.None);
}

await app.Services
    .GetRequiredService<IJobOperator>()
    .StartAsync(
        "dashboard-failed-demo",
        new JobParametersBuilder()
            .AddLong("run.id", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
            .ToJobParameters(),
        CancellationToken.None);

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(typeof(BilrostDashboard).Assembly);

app.Run();