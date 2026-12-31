using Bifrost.Data;
using Bifrost.Data.MySql;
using Bifrost.Data.Postgres;
using Bifrost.Data.Sqlite;
using Bifrost.Data.SqlServer;
using Bifrost.Extensions.DependencyInjection;
using Bifrost.Tests.Shared;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

using Npgsql;

namespace Bifrost.Extensions.DependencyInjection.Tests;

/// <summary>
/// Fluent registration path for every provider: <c>UsePostgres</c>, <c>UseSqlServer</c>,
/// <c>UseMySql</c>/<c>UseMariaDb</c>, <c>UseSqlite</c>, the shared <c>UseRelational</c> hook,
/// configuration-driven connection strings, guard clauses, and the startup services.
/// Nothing here opens a database connection: the unit suite covers the registration plumbing
/// that the integration fixtures bypass by calling registrars directly.
/// </summary>
public sealed class ProviderRegistrationTests
{
    const string Postgres = "Server=localhost;Port=1;Database=bifrost;Username=bifrost;Password=bifrost";
    const string SqlServer = "Server=localhost;Database=bifrost;Trusted_Connection=True";
    const string MySql = "Server=localhost;Port=1;Database=bifrost;User Id=bifrost;Password=bifrost";
    const string Sqlite = "Data Source=:memory:";

    static ServiceProvider Build(Action<BifrostBuilder> configure)
    {
        var services = new ServiceCollection();
        services.AddBifrost(configure);
        return services.BuildServiceProvider();
    }

    static void ExpectThrow<T>(Action action)
        where T : Exception
    {
        try
        {
            action();
            Assert.Fail($"expected {typeof(T).Name}");
        }
        catch (T)
        {
        }
    }

    [Test]
    public async Task UsePostgres_Registers_The_Postgres_Routing()
    {
        using ServiceProvider provider = Build(x => x.UsePostgres(Postgres));

        RelationalSqlDialect dialect = (RelationalSqlDialect)provider.GetRequiredService<ISqlDialect>();
        await Assert.That(dialect.GetType().Name).IsEqualTo(nameof(PostgresSqlDialect));
        await Assert.That(dialect.SchemaName).IsEqualTo("bifrost");
        await Assert.That(dialect.IdentityStrategy).IsEqualTo(IdentityStrategy.Sequence);
        await Assert.That(dialect.SupportsJsonColumn).IsTrue();
        await Assert.That(dialect.MaxContextBytes).IsEqualTo(1_048_576);

        await Assert.That(provider.GetRequiredService<IConnectionFactory>().GetType().Name)
            .IsEqualTo(nameof(PostgresConnectionFactory));
        await Assert.That(provider.GetRequiredService<NpgsqlDataSource>()).IsNotNull();
        await Assert.That(ReferenceEquals(
            provider.GetRequiredService<IJobExplorer>(),
            provider.GetRequiredService<IJobRepository>())).IsTrue();
    }

    [Test]
    public async Task UseSqlServer_Registers_The_SqlServer_Routing()
    {
        using ServiceProvider provider = Build(x => x.UseSqlServer(SqlServer));

        RelationalSqlDialect dialect = (RelationalSqlDialect)provider.GetRequiredService<ISqlDialect>();
        await Assert.That(dialect.GetType().Name).IsEqualTo(nameof(SqlServerSqlDialect));
        await Assert.That(dialect.SchemaName).IsEqualTo("bifrost");
        await Assert.That(dialect.IdentityStrategy).IsEqualTo(IdentityStrategy.Sequence);
        await Assert.That(dialect.SupportsJsonColumn).IsTrue();
        await Assert.That(provider.GetRequiredService<IConnectionFactory>().GetType().Name)
            .IsEqualTo(nameof(SqlServerConnectionFactory));
    }

    [Test]
    public async Task UseMySql_Registers_The_Prefixed_MySql_Routing()
    {
        using ServiceProvider provider = Build(x => x.UseMySql(MySql));

        RelationalSqlDialect dialect = (RelationalSqlDialect)provider.GetRequiredService<ISqlDialect>();
        await Assert.That(dialect.GetType().Name).IsEqualTo(nameof(MySqlSqlDialect));
        await Assert.That(dialect.SchemaName).IsEqualTo("bifrost");
        await Assert.That(dialect.IdentityStrategy).IsEqualTo(IdentityStrategy.AutoIncrement);
        await Assert.That(dialect.SupportsJsonColumn).IsFalse();
        // MySQL has no schema objects: the prefix is glued to the table name.
        await Assert.That(dialect.Qualify("BATCH_JOB_INSTANCE"))
            .IsEqualTo("`bifrost_BATCH_JOB_INSTANCE`");
        await Assert.That(provider.GetRequiredService<IConnectionFactory>().GetType().Name)
            .IsEqualTo(nameof(MySqlConnectionFactory));
    }

    [Test]
    public async Task UseMariaDb_Is_UseMySql()
    {
        using ServiceProvider provider = Build(x => x.UseMariaDb(MySql, "batch"));

        RelationalSqlDialect dialect = (RelationalSqlDialect)provider.GetRequiredService<ISqlDialect>();
        await Assert.That(dialect.GetType().Name).IsEqualTo(nameof(MySqlSqlDialect));
        await Assert.That(dialect.SchemaName).IsEqualTo("batch");
    }

    [Test]
    public async Task UseSqlite_Registers_The_Prefixed_Sqlite_Routing()
    {
        using ServiceProvider provider = Build(x => x.UseSqlite(Sqlite));

        RelationalSqlDialect dialect = (RelationalSqlDialect)provider.GetRequiredService<ISqlDialect>();
        await Assert.That(dialect.GetType().Name).IsEqualTo(nameof(SqliteSqlDialect));
        await Assert.That(dialect.SchemaName).IsEqualTo("bifrost");
        await Assert.That(dialect.SupportsJsonColumn).IsTrue();
        await Assert.That(dialect.IdentityStrategy).IsEqualTo(IdentityStrategy.AutoIncrement);
        await Assert.That(dialect.Qualify("BATCH_JOB_INSTANCE")).IsEqualTo("\"bifrost_BATCH_JOB_INSTANCE\"");
        await Assert.That(provider.GetRequiredService<IConnectionFactory>().GetType().Name)
            .IsEqualTo(nameof(SqliteConnectionFactory));
    }

    [Test]
    public async Task Registrars_Are_Named_By_Their_Provider()
    {
        await Assert.That(new PostgresRelationalRegistrar().ProviderName).IsEqualTo("postgres");
        await Assert.That(new SqlServerRelationalRegistrar().ProviderName).IsEqualTo("sqlserver");
        await Assert.That(new MySqlRelationalRegistrar().ProviderName).IsEqualTo("mysql");
        await Assert.That(new SqliteRelationalRegistrar().ProviderName).IsEqualTo("sqlite");
    }

    [Test]
    public async Task UseRegistrar_Takes_An_Any_Registrar()
    {
        using ServiceProvider provider = Build(x => x.UseRegistrar<SqliteRelationalRegistrar>(Sqlite));

        ISqlDialect dialect = provider.GetRequiredService<ISqlDialect>();
        await Assert.That(dialect.GetType().Name)
            .IsEqualTo(nameof(SqliteSqlDialect));
        await Assert.That(dialect.SchemaName).IsEqualTo("bifrost");
    }

    [Test]
    public async Task UseRelational_Uses_Bifrost_Schema_By_Default()
    {
        using ServiceProvider provider = Build(x => x.UseRelational(new SqliteRelationalRegistrar(), Sqlite));

        await Assert.That(provider.GetRequiredService<ISqlDialect>().SchemaName).IsEqualTo("bifrost");
    }

    [Test]
    public async Task Registration_Rejects_Missing_Arguments()
    {
        var builder = new BifrostBuilder(new ServiceCollection());
        ExpectThrow<ArgumentNullException>(() => builder.UseRelational(null!, Postgres));
        ExpectThrow<ArgumentException>(() => builder.UseRelational(new PostgresRelationalRegistrar(), string.Empty));
        ExpectThrow<ArgumentException>(() => builder.UseRelational(new PostgresRelationalRegistrar(), Postgres, string.Empty));
        ExpectThrow<ArgumentException>(() => builder.UsePostgres(string.Empty));
        ExpectThrow<ArgumentException>(() => builder.UsePostgres(Postgres, string.Empty));
        ExpectThrow<ArgumentException>(() => builder.UseSqlServer(string.Empty));
        ExpectThrow<ArgumentException>(() => builder.UseMySql(string.Empty));
        ExpectThrow<ArgumentException>(() => builder.UseMariaDb(string.Empty));
        ExpectThrow<ArgumentException>(() => builder.UseSqlite(string.Empty));
    }

    [Test]
    public async Task PostgresConnectionFactory_Accepts_A_Data_Source()
    {
        using NpgsqlDataSource dataSource = NpgsqlDataSource.Create(Postgres);
        var factory = new PostgresConnectionFactory(dataSource);
        await Assert.That(factory.GetType().Name).IsEqualTo(nameof(PostgresConnectionFactory));
        ExpectThrow<ArgumentNullException>(() => new PostgresConnectionFactory((string)null!));
    }

    [Test]
    public async Task GetBatchConnectionString_Reads_The_Named_Connection_String()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:bifrost"] = Sqlite })
            .Build();

        string? captured = null;
        var services = new ServiceCollection();
        services.AddBifrost(configuration, x =>
        {
            captured = x.GetBatchConnectionString();
            x.UseSqlite(captured);
        });

        await Assert.That(captured).IsEqualTo(Sqlite);
        using ServiceProvider provider = services.BuildServiceProvider();
        await Assert.That(provider.GetRequiredService<IConnectionFactory>().GetType().Name)
            .IsEqualTo(nameof(SqliteConnectionFactory));

        ExpectThrow<InvalidOperationException>(
            () => new BifrostBuilder(new ServiceCollection()).GetBatchConnectionString("missing"));
    }

    [Test]
    public async Task InMemory_Store_Is_Healthy_And_The_Worker_Launches_The_Job()
    {
        CountJob.Written.Clear();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddBifrost(x => x
            .UseInMemory()
            .AddJobWorker<CountJob>("run.id=7 file=orders.csv", runOnStartup: true)
            .AddHealthCheck());

        using ServiceProvider provider = services.BuildServiceProvider();
        foreach (IHostedService hosted in provider.GetRequiredService<IEnumerable<IHostedService>>())
        {
            await hosted.StartAsync(CancellationToken.None);
        }

        await Assert.That(CountJob.Written.Count).IsEqualTo(5);
        HealthReport report = await provider.GetRequiredService<HealthCheckService>()
            .CheckHealthAsync(CancellationToken.None);
        await Assert.That(report.Entries["bifrost"].Status).IsEqualTo(HealthStatus.Healthy);
        await Assert.That(report.Entries["bifrost"].Description).Contains("reachable");

        // The Spring-style parameter string is parsed with typed values.
        JobParameters parsed = provider.GetRequiredService<IJobExplorer>()
            .GetLastStepExecutions().First().JobParameters;
        await Assert.That(parsed.GetAsLong("run.id")).IsEqualTo(7L);
        await Assert.That(parsed.GetAsString("file")).IsEqualTo("orders.csv");
    }

    [Test]
    public async Task A_Worker_With_RunOnStartup_False_Does_Not_Launch()
    {
        CountJob.Written.Clear();
        using ServiceProvider provider = Build(x => x
            .UseInMemory()
            .AddJobWorker<CountJob>("run.id=1", runOnStartup: false));

        foreach (IHostedService hosted in provider.GetRequiredService<IEnumerable<IHostedService>>())
        {
            await hosted.StartAsync(CancellationToken.None);
        }

        await Assert.That(CountJob.Written.IsEmpty).IsTrue();
    }

    [Test]
    public async Task EnsureSchemaOnStartup_Adds_The_Schema_Hosted_Service()
    {
        string database = Path.Combine(Path.GetTempPath(), $"bifrost-reg-{Guid.NewGuid():N}.db");
        try
        {
            using ServiceProvider provider = Build(x => x
                .UseSqlite($"Data Source={database}")
                .EnsureSchemaOnStartup(true));

            List<IHostedService> hosted = [.. provider.GetRequiredService<IEnumerable<IHostedService>>()];
            BifrostSchemaInitializationService initializer = hosted
                .OfType<BifrostSchemaInitializationService>().First();
            await Assert.That(hosted.Count).IsEqualTo(1);
            await initializer.StartAsync(CancellationToken.None);

            await AssertSchemaTables($"Data Source={database}");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(database);
        }
    }

    [Test]
    public async Task EnsureSchemaOnStartup_Runs_Before_A_Startup_Job_Worker()
    {
        string database = Path.Combine(Path.GetTempPath(), $"bifrost-worker-{Guid.NewGuid():N}.db");
        try
        {
            using ServiceProvider provider = Build(x => x
                .UseSqlite($"Data Source={database}")
                .EnsureSchemaOnStartup()
                .AddJobWorker<CountJob>("run.id=1"));

            foreach (IHostedService hosted in provider.GetRequiredService<IEnumerable<IHostedService>>())
            {
                await hosted.StartAsync(CancellationToken.None);
            }

            await Assert.That(provider.GetRequiredService<IJobExplorer>().GetLastStepExecutions().Any()).IsTrue();
            await AssertSchemaTables($"Data Source={database}");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(database);
        }
    }

    [Test]
    public async Task Schema_Initialization_Is_Off_By_Default()
    {
        using ServiceProvider provider = Build(x => x.UseSqlite(Sqlite));
        await Assert.That(provider
            .GetRequiredService<IEnumerable<IHostedService>>()
            .OfType<BifrostSchemaInitializationService>().Count()).IsEqualTo(0);
    }

    static async Task AssertSchemaTables(string connectionString)
    {
        using var connection = new SqliteConnectionFactory(connectionString).GetConnection();
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT name FROM sqlite_master WHERE type='table' AND name LIKE 'bifrost_%' ORDER BY name";
        using var reader = await command.ExecuteReaderAsync();
        List<string> names = [];
        while (await reader.ReadAsync())
        {
            names.Add(reader.GetString(0));
        }

        await Assert.That(names.Count).IsEqualTo(7); // 6 batch tables + the counter table
        await Assert.That(names).Contains("bifrost_BATCH_JOB_INSTANCE");
    }
}