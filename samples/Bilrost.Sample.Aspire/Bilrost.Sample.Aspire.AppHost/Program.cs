using Aspire.Hosting;

using Bilrost.Aspire.Hosting;

var builder = DistributedApplication.CreateBuilder(args);

var database = builder.AddBilrostPostgres("bilrost-database");

builder.AddDotnetProject(
        "bilrost-worker",
        "../Bilrost.Sample.Aspire.Service/Bilrost.Sample.Aspire.Service.csproj")
    .WithBilrostReference(database, "bilrost");

builder.Build().Run();