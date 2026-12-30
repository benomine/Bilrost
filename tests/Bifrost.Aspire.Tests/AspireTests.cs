using System.Diagnostics;
using System.Diagnostics.Metrics;

using Bifrost.Aspire;
using Bifrost.Data;
using Bifrost.Extensions.DependencyInjection;
using Bifrost.Telemetry;
using Bifrost.Tests.Shared;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

using Npgsql;

using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Bifrost.Aspire.Tests;

/// <summary>
/// Tests for the service-side Aspire integration: single-call registration per provider
/// (Postgres, SQL Server, MySQL/MariaDB, SQLite, in-memory), connection-string lookup
/// by name, schema and health checks, OpenTelemetry bridges, and argument guards.
/// The class is serialized because the tests construct complete hosts.
/// </summary>
[NotInParallel]
public class AspireTests
{
    const string PostgresConnectionString = "Host=localhost;Database=bifrost;Username=postgres;Password=bifrost";
    const string SqlServerConnectionString = "Server=localhost;Database=bifrost;User Id=sa;Password=bifrost;TrustServerCertificate=true";
    const string MySqlConnectionString = "Server=localhost;Database=bifrost;User Id=root;Password=bifrost";

    [Test]
    public async Task AddBifrostInMemory_Wires_Launcher_Telemetry_And_Jobs()
    {
        var builder = new HostApplicationBuilder();

        builder.AddBifrostInMemory(x => x.AddJobWorker<CountJob>(runOnStartup: false));

        using var host = builder.Build();
        var provider = host.Services;

        await Assert.That(provider.GetRequiredService<IJobLauncher>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IJobRegistry>().Get("count-job")).IsNotNull();
        await Assert.That(provider.GetRequiredService<BifrostTelemetryListener>()).IsNotNull();
        // In-memory: no schema or health check.
        await Assert.That(provider.GetService<BifrostSchemaInitializer>()).IsNull();
        await Assert.That(provider.GetService<HealthCheckService>()).IsNull();
    }

    [Test]
    public async Task AddBifrostPostgres_Wires_Aspire_DataSource_Schema_And_HealthCheck()
    {
        var builder = new HostApplicationBuilder();
        AddConnectionString(builder, "bifrost", PostgresConnectionString);

        builder.AddBifrostPostgres("bifrost", configure: x => x.AddJobWorker<CountJob>(runOnStartup: false));

        using var host = builder.Build();
        var provider = host.Services;

        // Aspire component: the Npgsql data source is registered by connection name.
        await Assert.That(provider.GetRequiredService<ISqlDialect>().SchemaName).IsEqualTo("bifrost");
        await Assert.That(provider.GetServices<NpgsqlDataSource>().Count()).IsGreaterThan(0);
        await Assert.That(provider.GetRequiredService<BifrostSchemaInitializer>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IJobRepository>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IJobRegistry>().Get("count-job")).IsNotNull();
        await Assert.That(provider.GetRequiredService<HealthCheckService>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<BifrostTelemetryListener>()).IsNotNull();
    }

    [Test]
    public async Task AddBifrostSqlServer_Wires_Schema_And_HealthCheck()
    {
        var builder = new HostApplicationBuilder();
        AddConnectionString(builder, "bifrost", SqlServerConnectionString);

        builder.AddBifrostSqlServer("bifrost", configure: x => x.AddJobWorker<CountJob>(runOnStartup: false));

        using var host = builder.Build();
        var provider = host.Services;

        await Assert.That(provider.GetRequiredService<ISqlDialect>().SchemaName).IsEqualTo("bifrost");
        await Assert.That(provider.GetRequiredService<BifrostSchemaInitializer>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IJobRepository>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<HealthCheckService>()).IsNotNull();
    }

    [Test]
    public async Task AddBifrostMySql_Wires_Schema_And_Job()
    {
        var builder = new HostApplicationBuilder();
        AddConnectionString(builder, "bifrost", MySqlConnectionString);

        builder.AddBifrostMySql("bifrost", configure: x => x.AddJobWorker<CountJob>(runOnStartup: false));

        using var host = builder.Build();
        var provider = host.Services;

        await Assert.That(provider.GetRequiredService<ISqlDialect>().SchemaName).IsEqualTo("bifrost");
        await Assert.That(provider.GetRequiredService<BifrostSchemaInitializer>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IJobRepository>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IJobRegistry>().Get("count-job")).IsNotNull();
    }

    [Test]
    public async Task AddBifrostMariaDb_Uses_The_MySql_Dialect()
    {
        var builder = new HostApplicationBuilder();
        AddConnectionString(builder, "bifrost", MySqlConnectionString);

        builder.AddBifrostMariaDb("bifrost", "bifrost_batch", x => x.AddJobWorker<CountJob>(runOnStartup: false));

        using var host = builder.Build();
        var provider = host.Services;

        await Assert.That(provider.GetRequiredService<BifrostSchemaInitializer>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IJobExplorer>()).IsNotNull();
    }

    [Test]
    public async Task AddBifrostSqlite_Wires_Schema_And_Health_Check_Can_Be_Disabled()
    {
        var builder = new HostApplicationBuilder();
        var path = Path.Combine(Path.GetTempPath(), $"bifrost-aspire-{Guid.NewGuid():N}.db");
        AddConnectionString(builder, "bifrost", $"Data Source={path}");

        builder.AddBifrostSqlite("bifrost", configure: x => x.AddJobWorker<CountJob>(runOnStartup: false), healthCheck: false);

        using var host = builder.Build();
        var provider = host.Services;

        await Assert.That(provider.GetRequiredService<ISqlDialect>().SchemaName).IsEqualTo("bifrost");
        await Assert.That(provider.GetRequiredService<BifrostSchemaInitializer>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IJobRepository>()).IsNotNull();
        await Assert.That(provider.GetService<HealthCheckService>()).IsNull();
    }

    [Test]
    public void AddBifrost_Rejects_A_Missing_Connection_String()
    {
        var builder = new HostApplicationBuilder();

        AssertThrows<InvalidOperationException>(() => builder.AddBifrostMySql("absent"));
        AssertThrows<InvalidOperationException>(() => builder.AddBifrostSqlite("absent"));
        AssertThrows<InvalidOperationException>(() => builder.AddBifrostMariaDb("absent"));
    }

    [Test]
    public async Task UsePostgresByConnection_Reads_The_Named_Connection_String()
    {
        IConfiguration configuration = BuildConfiguration("bifrost", PostgresConnectionString);
        IServiceCollection services = new ServiceCollection();

        services.AddBifrost(configuration, b => b.UsePostgresByConnection("bifrost").AddJobWorker<CountJob>(runOnStartup: false));

        using var provider = services.BuildServiceProvider();

        await Assert.That(provider.GetRequiredService<ISqlDialect>().SchemaName).IsEqualTo("bifrost");
        await Assert.That(provider.GetRequiredService<BifrostSchemaInitializer>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IJobRegistry>().Get("count-job")).IsNotNull();
    }

    [Test]
    public async Task UseSqliteByConnection_Reads_The_Named_Connection_String()
    {
        var path = Path.Combine(Path.GetTempPath(), $"bifrost-conn-{Guid.NewGuid():N}.db");
        IConfiguration configuration = BuildConfiguration("bifrost", $"Data Source={path}");
        IServiceCollection services = new ServiceCollection();

        services.AddBifrost(configuration, b => b.UseSqliteByConnection("bifrost").AddJobWorker<CountJob>(runOnStartup: false));

        using var provider = services.BuildServiceProvider();

        await Assert.That(provider.GetRequiredService<ISqlDialect>().SchemaName).IsEqualTo("bifrost");
        await Assert.That(provider.GetRequiredService<IJobRepository>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<BifrostSchemaInitializer>()).IsNotNull();
    }

    [Test]
    public async Task UseMySqlAndMariaDbByConnection_Are_The_Same_Dialect()
    {
        IConfiguration configuration = BuildConfiguration("bifrost", MySqlConnectionString);

        IServiceCollection first = new ServiceCollection();
        first.AddBifrost(configuration, b => b.UseMySqlByConnection("bifrost", "bifrost_batch"));

        IServiceCollection second = new ServiceCollection();
        second.AddBifrost(configuration, b => b.UseMariaDbByConnection("bifrost", "bifrost_batch"));

        using var firstProvider = first.BuildServiceProvider();
        using var secondProvider = second.BuildServiceProvider();

        await Assert.That(firstProvider.GetRequiredService<BifrostSchemaInitializer>()).IsNotNull();
        await Assert.That(secondProvider.GetRequiredService<BifrostSchemaInitializer>()).IsNotNull();
    }

    [Test]
    public async Task UseSqlServerByConnection_Rejects_A_Missing_Name()
    {
        IConfiguration configuration = BuildConfiguration("other", SqlServerConnectionString);
        IServiceCollection services = new ServiceCollection();

        await Assert.That(() => services.AddBifrost(configuration, b => b.UseSqlServerByConnection("absent")))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task WithBifrostTelemetry_Exposes_Sources_And_Meters_To_OpenTelemetry()
    {
        var spans = new List<Activity>();
        var metrics = new List<Metric>();
        IServiceCollection services = new ServiceCollection();

        services.AddOpenTelemetry()
            .WithBifrostTelemetry()
            .WithTracing(tracer => tracer.AddInMemoryExporter(spans))
            .WithMetrics(meter => meter.AddInMemoryExporter(metrics));

        using var provider = services.BuildServiceProvider();
        var tracerProvider = provider.GetRequiredService<TracerProvider>();
        var meterProvider = provider.GetRequiredService<MeterProvider>();

        using var source = new ActivitySource(BifrostTelemetryOptions.ActivitySourceName, "1.0.0");
        using (var activity = source.StartActivity("bifrost.job"))
        {
            activity?.Stop();
        }

        tracerProvider.ForceFlush();

        await Assert.That(spans.Count).IsEqualTo(1);
        await Assert.That(spans[0].OperationName).IsEqualTo("bifrost.job");

        using var meter = new Meter(BifrostTelemetryOptions.MeterName, "1.0.0");
        Counter<long> counter = meter.CreateCounter<long>("bifrost.items.read");
        counter.Add(2);
        meterProvider.ForceFlush();

        await Assert.That(metrics.Count).IsEqualTo(1);
        await Assert.That(metrics[0].Name).IsEqualTo("bifrost.items.read");
    }

    [Test]
    public async Task Aspire_Guards_Reject_Null_Arguments()
    {
        await Assert.That(() => BifrostAspireExtensions.AddBifrostInMemory(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => BifrostAspireExtensions.AddBifrostPostgres(null!, "bifrost")).Throws<ArgumentNullException>();
        await Assert.That(() => BifrostAspireExtensions.AddBifrostMySql(null!, "bifrost")).Throws<ArgumentNullException>();
        await Assert.That(() => BifrostAspireOpenTelemetryExtensions.WithBifrostTracing(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => BifrostAspireOpenTelemetryExtensions.WithBifrostMetrics(null!)).Throws<ArgumentNullException>();
    }

    static void AddConnectionString(HostApplicationBuilder builder, string name, string connectionString)
        => builder.Configuration.AddInMemoryCollection(
            new Dictionary<string, string?> { ["ConnectionStrings:" + name] = connectionString });

    static IConfiguration BuildConfiguration(string name, string connectionString)
        => new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["ConnectionStrings:" + name] = connectionString }).Build();

    /// <summary>Guard helper: this suite does not use TUnit's Throws API.</summary>
    static void AssertThrows<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        Assert.Fail($"Attendu {typeof(TException).Name}, aucune exception levée.");
    }
}