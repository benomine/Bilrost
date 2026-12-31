using Bilrost.Aspire;
using Bilrost.Samples.Aspire.Service;
using Bilrost.Telemetry;

using Microsoft.Extensions.Hosting;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
string parameters = $"run.id={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";

builder.AddBilrostPostgres(
    "bilrost",
    configure: options => options.AddJobWorker<AspireDemoJob>(parameters));
builder.AddOpenTelemetry().WithBilrostTelemetry();

using IHost host = builder.Build();
await host.RunAsync();