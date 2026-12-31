using Bifrost.Data;
using Bifrost.Data.Sqlite;
using Bifrost.Extensions.DependencyInjection;
using Bifrost.Samples.Worker;

using Microsoft.Extensions.Hosting;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

string dataDirectory = Path.Combine(AppContext.BaseDirectory, "App_Data");
Directory.CreateDirectory(dataDirectory);
string connectionString = $"Data Source={Path.Combine(dataDirectory, "bifrost.db")}";
string parameters = $"run.id={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";

builder.Services.AddBifrost(options => options
    .UseRelational(new SqliteRelationalRegistrar(), connectionString, schemaName: "bifrost")
    .EnsureSchemaOnStartup()
    .AddJobWorker<WorkerDemoJob>(parameters));

using IHost host = builder.Build();
await host.RunAsync();