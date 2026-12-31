using Bifrost.Aspire;
using Bifrost.Samples.Aspire.Service;
using Bifrost.Telemetry;

using Microsoft.Extensions.Hosting;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
string parameters = $"run.id={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";

builder.AddBifrostPostgres(
    "bifrost",
    configure: options => options.AddJobWorker<AspireDemoJob>(parameters));
builder.AddOpenTelemetry().WithBifrostTelemetry();

using IHost host = builder.Build();
await host.RunAsync();