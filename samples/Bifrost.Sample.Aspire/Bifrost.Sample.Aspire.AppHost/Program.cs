using Aspire.Hosting;

using Bifrost.Aspire.Hosting;

var builder = DistributedApplication.CreateBuilder(args);

var database = builder.AddBifrostPostgres("bifrost-database");

builder.AddDotnetProject(
        "bifrost-worker",
        "../Bifrost.Sample.Aspire.Service/Bifrost.Sample.Aspire.Service.csproj")
    .WithBifrostReference(database, "bifrost");

builder.Build().Run();