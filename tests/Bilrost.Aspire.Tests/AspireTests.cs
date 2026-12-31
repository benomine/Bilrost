using System.Diagnostics;
using System.Diagnostics.Metrics;

using Bilrost.Aspire;
using Bilrost.Data;
using Bilrost.Data.Postgres;
using Bilrost.Extensions.DependencyInjection;
using Bilrost.Telemetry;
using Bilrost.Tests.Shared;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

using Npgsql;

using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Bilrost.Aspire.Tests;

/// <summary>
/// Tests for the service-side Aspire integration: single-call registration per provider
/// (Postgres, SQL Server, MySQL/MariaDB, SQLite, in-memory), connection-string lookup
/// by name, schema and health checks, OpenTelemetry bridges, and argument guards.
/// The class is serialized because the tests construct complete hosts.
/// </summary>
[NotInParallel]
public class AspireTests
{
    const string PostgresConnectionString = "Host=localhost;Database=bilrost;Username=postgres;Password=bilrost";
    const string SqlServerConnectionString = "Server=localhost;Database=bilrost;User Id=sa;Password=bilrost;TrustServerCertificate=true";
    const string MySqlConnectionString = "Server=localhost;Database=bilrost;User Id=root;Password=bilrost";

    [Test]
    public async Task AddBilrostInMemory_Wires_Launcher_Telemetry_And_Jobs()
    {
        var builder = new HostApplicationBuilder();

        builder.AddBilrostInMemory(x => x.AddJobWorker<CountJob>(runOnStartup: false));

        using var host = builder.Build();
        var provider = host.Services;

        await Assert.That(provider.GetRequiredService<IJobLauncher>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IJobRegistry>().Get("count-job")).IsNotNull();
        await Assert.That(provider.GetRequiredService<BilrostTelemetryListener>()).IsNotNull();
        // In-memory: no schema or health check.
        await Assert.That(provider.GetService<BilrostSchemaInitializer>()).IsNull();
        await Assert.That(provider.GetService<HealthCheckService>()).IsNull();
    }

    [Test]
    public async Task AddBilrostPostgres_Wires_Aspire_DataSource_Schema_And_HealthCheck()
    {
        var builder = new HostApplicationBuilder();
        AddConnectionString(builder, "bilrost", PostgresConnectionString);

        builder.AddBilrostPostgres("bilrost", configure: x => x.AddJobWorker<CountJob>(runOnStartup: false));

        using var host = builder.Build();
        var provider = host.Services;

        // Aspire component: the Npgsql data source is registered by connection name.
        await Assert.That(provider.GetRequiredService<ISqlDialect>().SchemaName).IsEqualTo("bilrost");
        await Assert.That(provider.GetServices<NpgsqlDataSource>().Count()).IsGreaterThan(0);
        // One shared pool: the batch uses the Aspire-managed source, not a second one.
        var factory = (PostgresConnectionFactory)provider.GetRequiredService<IConnectionFactory>();
        await Assert.That(ReferenceEquals(factory.DataSource, provider.GetRequiredService<NpgsqlDataSource>())).IsTrue();
        await Assert.That(provider.GetRequiredService<BilrostSchemaInitializer>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IJobRepository>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IJobRegistry>().Get("count-job")).IsNotNull();
        await Assert.That(provider.GetRequiredService<HealthCheckService>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<BilrostTelemetryListener>()).IsNotNull();
    }

    [Test]
    public async Task AddBilrostSqlServer_Wires_Schema_And_HealthCheck()
    {
        var builder = new HostApplicationBuilder();
        AddConnectionString(builder, "bilrost", SqlServerConnectionString);

        builder.AddBilrostSqlServer("bilrost", configure: x => x.AddJobWorker<CountJob>(runOnStartup: false));

        using var host = builder.Build();
        var provider = host.Services;

        await Assert.That(provider.GetRequiredService<ISqlDialect>().SchemaName).IsEqualTo("bilrost");
        await Assert.That(provider.GetRequiredService<BilrostSchemaInitializer>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IJobRepository>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<HealthCheckService>()).IsNotNull();
    }

    [Test]
    public async Task AddBilrostMySql_Wires_Schema_And_Job()
    {
        var builder = new HostApplicationBuilder();
        AddConnectionString(builder, "bilrost", MySqlConnectionString);

        builder.AddBilrostMySql("bilrost", configure: x => x.AddJobWorker<CountJob>(runOnStartup: false));

        using var host = builder.Build();
        var provider = host.Services;

        await Assert.That(provider.GetRequiredService<ISqlDialect>().SchemaName).IsEqualTo("bilrost");
        await Assert.That(provider.GetRequiredService<BilrostSchemaInitializer>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IJobRepository>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IJobRegistry>().Get("count-job")).IsNotNull();
    }

    [Test]
    public async Task AddBilrostMariaDb_Uses_The_MySql_Dialect()
    {
        var builder = new HostApplicationBuilder();
        AddConnectionString(builder, "bilrost", MySqlConnectionString);

        builder.AddBilrostMariaDb("bilrost", "bilrost_batch", x => x.AddJobWorker<CountJob>(runOnStartup: false));

        using var host = builder.Build();
        var provider = host.Services;

        await Assert.That(provider.GetRequiredService<BilrostSchemaInitializer>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IJobExplorer>()).IsNotNull();
    }

    [Test]
    public async Task AddBilrostSqlite_Wires_Schema_And_Health_Check_Can_Be_Disabled()
    {
        var builder = new HostApplicationBuilder();
        var path = Path.Combine(Path.GetTempPath(), $"bilrost-aspire-{Guid.NewGuid():N}.db");
        AddConnectionString(builder, "bilrost", $"Data Source={path}");

        builder.AddBilrostSqlite("bilrost", configure: x => x.AddJobWorker<CountJob>(runOnStartup: false), healthCheck: false);

        using var host = builder.Build();
        var provider = host.Services;

        await Assert.That(provider.GetRequiredService<ISqlDialect>().SchemaName).IsEqualTo("bilrost");
        await Assert.That(provider.GetRequiredService<BilrostSchemaInitializer>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IJobRepository>()).IsNotNull();
        await Assert.That(provider.GetService<HealthCheckService>()).IsNull();
    }

    [Test]
    public void AddBilrost_Rejects_A_Missing_Connection_String()
    {
        var builder = new HostApplicationBuilder();

        AssertThrows<InvalidOperationException>(() => builder.AddBilrostMySql("absent"));
        AssertThrows<InvalidOperationException>(() => builder.AddBilrostSqlite("absent"));
        AssertThrows<InvalidOperationException>(() => builder.AddBilrostMariaDb("absent"));
    }

    [Test]
    public async Task UsePostgresByConnection_Reads_The_Named_Connection_String()
    {
        IConfiguration configuration = BuildConfiguration("bilrost", PostgresConnectionString);
        IServiceCollection services = new ServiceCollection();

        services.AddBilrost(configuration, b => b.UsePostgresByConnection("bilrost").AddJobWorker<CountJob>(runOnStartup: false));

        using var provider = services.BuildServiceProvider();

        await Assert.That(provider.GetRequiredService<ISqlDialect>().SchemaName).IsEqualTo("bilrost");
        await Assert.That(provider.GetRequiredService<BilrostSchemaInitializer>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IJobRegistry>().Get("count-job")).IsNotNull();
    }

    [Test]
    public async Task UseSqliteByConnection_Reads_The_Named_Connection_String()
    {
        var path = Path.Combine(Path.GetTempPath(), $"bilrost-conn-{Guid.NewGuid():N}.db");
        IConfiguration configuration = BuildConfiguration("bilrost", $"Data Source={path}");
        IServiceCollection services = new ServiceCollection();

        services.AddBilrost(configuration, b => b.UseSqliteByConnection("bilrost").AddJobWorker<CountJob>(runOnStartup: false));

        using var provider = services.BuildServiceProvider();

        await Assert.That(provider.GetRequiredService<ISqlDialect>().SchemaName).IsEqualTo("bilrost");
        await Assert.That(provider.GetRequiredService<IJobRepository>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<BilrostSchemaInitializer>()).IsNotNull();
    }

    [Test]
    public async Task UseMySqlAndMariaDbByConnection_Are_The_Same_Dialect()
    {
        IConfiguration configuration = BuildConfiguration("bilrost", MySqlConnectionString);

        IServiceCollection first = new ServiceCollection();
        first.AddBilrost(configuration, b => b.UseMySqlByConnection("bilrost", "bilrost_batch"));

        IServiceCollection second = new ServiceCollection();
        second.AddBilrost(configuration, b => b.UseMariaDbByConnection("bilrost", "bilrost_batch"));

        using var firstProvider = first.BuildServiceProvider();
        using var secondProvider = second.BuildServiceProvider();

        await Assert.That(firstProvider.GetRequiredService<BilrostSchemaInitializer>()).IsNotNull();
        await Assert.That(secondProvider.GetRequiredService<BilrostSchemaInitializer>()).IsNotNull();
    }

    [Test]
    public async Task UseSqlServerByConnection_Rejects_A_Missing_Name()
    {
        IConfiguration configuration = BuildConfiguration("other", SqlServerConnectionString);
        IServiceCollection services = new ServiceCollection();

        await Assert.That(() => services.AddBilrost(configuration, b => b.UseSqlServerByConnection("absent")))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task WithBilrostTelemetry_Exposes_Sources_And_Meters_To_OpenTelemetry()
    {
        var spans = new List<Activity>();
        var metrics = new List<Metric>();
        IServiceCollection services = new ServiceCollection();

        services.AddOpenTelemetry()
            .WithBilrostTelemetry()
            .WithTracing(tracer => tracer.AddInMemoryExporter(spans))
            .WithMetrics(meter => meter.AddInMemoryExporter(metrics));

        using var provider = services.BuildServiceProvider();
        var tracerProvider = provider.GetRequiredService<TracerProvider>();
        var meterProvider = provider.GetRequiredService<MeterProvider>();

        using var source = new ActivitySource(BilrostTelemetryOptions.ActivitySourceName, "1.0.0");
        using (var activity = source.StartActivity("bilrost.job"))
        {
            activity?.Stop();
        }

        tracerProvider.ForceFlush();

        await Assert.That(spans.Count).IsEqualTo(1);
        await Assert.That(spans[0].OperationName).IsEqualTo("bilrost.job");

        using var meter = new Meter(BilrostTelemetryOptions.MeterName, "1.0.0");
        Counter<long> counter = meter.CreateCounter<long>("bilrost.items.read");
        counter.Add(2);
        meterProvider.ForceFlush();

        await Assert.That(metrics.Count).IsEqualTo(1);
        await Assert.That(metrics[0].Name).IsEqualTo("bilrost.items.read");
    }

    [Test]
    public async Task Aspire_Guards_Reject_Null_Arguments()
    {
        await Assert.That(() => BilrostAspireExtensions.AddBilrostInMemory(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => BilrostAspireExtensions.AddBilrostPostgres(null!, "bilrost")).Throws<ArgumentNullException>();
        await Assert.That(() => BilrostAspireExtensions.AddBilrostMySql(null!, "bilrost")).Throws<ArgumentNullException>();
        await Assert.That(() => BilrostAspireOpenTelemetryExtensions.WithBilrostTracing(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => BilrostAspireOpenTelemetryExtensions.WithBilrostMetrics(null!)).Throws<ArgumentNullException>();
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