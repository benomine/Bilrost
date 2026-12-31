using Bilrost.Data;
using Bilrost.Data.Sqlite;
using Bilrost.Extensions.DependencyInjection;
using Bilrost.Samples.Worker;

using Microsoft.Extensions.Hosting;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

string dataDirectory = Path.Combine(AppContext.BaseDirectory, "App_Data");
Directory.CreateDirectory(dataDirectory);
string connectionString = $"Data Source={Path.Combine(dataDirectory, "bilrost.db")}";
string parameters = $"run.id={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";

builder.Services.AddBilrost(options => options
    .UseRelational(new SqliteRelationalRegistrar(), connectionString, schemaName: "bilrost")
    .EnsureSchemaOnStartup()
    .AddJobWorker<WorkerDemoJob>(parameters));

using IHost host = builder.Build();
await host.RunAsync();