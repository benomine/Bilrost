using System.Data.Common;

using Bilrost.Data;
using Bilrost.Data.MySql;
using Bilrost.Data.Postgres;
using Bilrost.Data.Sqlite;
using Bilrost.Data.SqlServer;
using Bilrost.Extensions.DependencyInjection;
using Bilrost.Tests.Shared;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

using MySqlConnector;
using Npgsql;

namespace Bilrost.Extensions.DependencyInjection.Tests;

/// <summary>
/// Fluent registration path for every provider: <c>UsePostgres</c>, <c>UseSqlServer</c>,
/// <c>UseMySql</c>/<c>UseMariaDb</c>, <c>UseSqlite</c>, the shared <c>UseRelational</c> hook,
/// configuration-driven connection strings, guard clauses, and the startup services.
/// Nothing here opens a database connection: the unit suite covers the registration plumbing
/// that the integration fixtures bypass by calling registrars directly.
/// </summary>
public sealed class ProviderRegistrationTests
{
    const string Postgres = "Server=localhost;Port=1;Database=bilrost;Username=bilrost;Password=bilrost";
    const string SqlServer = "Server=localhost;Database=bilrost;Trusted_Connection=True";
    const string MySql = "Server=localhost;Port=1;Database=bilrost;User Id=bilrost;Password=bilrost";
    const string Sqlite = "Data Source=:memory:";

    static ServiceProvider Build(Action<BilrostBuilder> configure)
    {
        var services = new ServiceCollection();
        services.AddBilrost(configure);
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
        await Assert.That(dialect.SchemaName).IsEqualTo("bilrost");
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
        await Assert.That(dialect.SchemaName).IsEqualTo("bilrost");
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
        await Assert.That(dialect.SchemaName).IsEqualTo("bilrost");
        await Assert.That(dialect.IdentityStrategy).IsEqualTo(IdentityStrategy.AutoIncrement);
        await Assert.That(dialect.SupportsJsonColumn).IsFalse();
        // MySQL has no schema objects: the prefix is glued to the table name.
        await Assert.That(dialect.Qualify("BATCH_JOB_INSTANCE"))
            .IsEqualTo("`bilrost_BATCH_JOB_INSTANCE`");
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
        await Assert.That(dialect.SchemaName).IsEqualTo("bilrost");
        await Assert.That(dialect.SupportsJsonColumn).IsTrue();
        await Assert.That(dialect.IdentityStrategy).IsEqualTo(IdentityStrategy.AutoIncrement);
        await Assert.That(dialect.Qualify("BATCH_JOB_INSTANCE")).IsEqualTo("\"bilrost_BATCH_JOB_INSTANCE\"");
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
        await Assert.That(dialect.SchemaName).IsEqualTo("bilrost");
    }

    [Test]
    public async Task UseRelational_Uses_Bilrost_Schema_By_Default()
    {
        using ServiceProvider provider = Build(x => x.UseRelational(new SqliteRelationalRegistrar(), Sqlite));

        await Assert.That(provider.GetRequiredService<ISqlDialect>().SchemaName).IsEqualTo("bilrost");
    }

    [Test]
    public async Task Registration_Rejects_Missing_Arguments()
    {
        var builder = new BilrostBuilder(new ServiceCollection());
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
    public async Task UsePostgres_Injects_A_Data_Source_Built_By_The_Caller()
    {
        using NpgsqlDataSource dataSource = NpgsqlDataSource.Create(Postgres);
        using ServiceProvider provider = Build(x => x.UsePostgres(dataSource, "batch"));

        // One pool: the injected source is the instance handed in, and the factory uses it.
        await Assert.That(ReferenceEquals(provider.GetRequiredService<NpgsqlDataSource>(), dataSource)).IsTrue();
        await Assert.That(ReferenceEquals(provider.GetRequiredService<DbDataSource>(), dataSource)).IsTrue();
        await Assert.That(provider.GetRequiredService<IConnectionFactory>().GetType().Name)
            .IsEqualTo(nameof(PostgresConnectionFactory));
        await Assert.That(provider.GetRequiredService<ISqlDialect>().SchemaName).IsEqualTo("batch");
        await Assert.That(ReferenceEquals(
            provider.GetRequiredService<IJobExplorer>(),
            provider.GetRequiredService<IJobRepository>())).IsTrue();
    }

    [Test]
    public async Task UseRegistrar_Takes_A_Data_Source()
    {
        using NpgsqlDataSource dataSource = NpgsqlDataSource.Create(Postgres);
        using ServiceProvider provider = Build(x => x.UseRegistrar<PostgresRelationalRegistrar>(dataSource));

        await Assert.That(ReferenceEquals(provider.GetRequiredService<NpgsqlDataSource>(), dataSource)).IsTrue();
        await Assert.That(provider.GetRequiredService<ISqlDialect>().SchemaName).IsEqualTo("bilrost");
    }

    [Test]
    public async Task Data_Source_Registration_Rejects_Missing_Arguments()
    {
        using NpgsqlDataSource postgres = NpgsqlDataSource.Create(Postgres);
        using MySqlDataSource mysql = new MySqlDataSourceBuilder(MySql).Build();
        var builder = new BilrostBuilder(new ServiceCollection());

        ExpectThrow<ArgumentNullException>(() => builder.UsePostgres((NpgsqlDataSource)null!));
        ExpectThrow<ArgumentNullException>(() => builder.UseRelational(new PostgresRelationalRegistrar(), (DbDataSource)null!));
        ExpectThrow<ArgumentNullException>(() => builder.UsePostgres((string)null!));
        ExpectThrow<ArgumentException>(() => builder.UsePostgres(postgres, string.Empty));
        // Postgres only takes NpgsqlDataSource; the other providers take connection strings only.
        ExpectThrow<ArgumentException>(() => builder.UseRelational(new PostgresRelationalRegistrar(), mysql));
        ExpectThrow<NotSupportedException>(
            () => ((IBilrostRelationalRegistrar)new SqliteRelationalRegistrar())
                .Register(new ServiceCollection(), mysql, "bilrost"));
    }

    [Test]
    public async Task UsePostgres_Resolves_A_Data_Source_When_The_Provider_Is_Built()
    {
        using NpgsqlDataSource postgres = NpgsqlDataSource.Create(Postgres);
        var services = new ServiceCollection();
        services.AddSingleton<NpgsqlDataSource>(postgres);
        var builder = new BilrostBuilder(services);

        // The source is registered by the application, not by Bilrost: the factory pulls it at build time.
        builder.UsePostgres(sp => sp.GetRequiredService<NpgsqlDataSource>(), "batch");

        using ServiceProvider provider = services.BuildServiceProvider();
        var factory = (PostgresConnectionFactory)provider.GetRequiredService<IConnectionFactory>();
        await Assert.That(ReferenceEquals(factory.DataSource, postgres)).IsTrue();
        await Assert.That(provider.GetRequiredService<ISqlDialect>().SchemaName).IsEqualTo("batch");
        await Assert.That(ReferenceEquals(
            provider.GetRequiredService<IJobExplorer>(),
            provider.GetRequiredService<IJobRepository>())).IsTrue();
    }

    [Test]
    public async Task Deferred_Data_Source_Rejects_Missing_Arguments()
    {
        using MySqlDataSource mysql = new MySqlDataSourceBuilder(MySql).Build();
        var builder = new BilrostBuilder(new ServiceCollection());

        ExpectThrow<ArgumentNullException>(
            () => builder.UsePostgres((Func<IServiceProvider, NpgsqlDataSource>)null!));
        ExpectThrow<ArgumentNullException>(
            () => builder.UseRelational(new PostgresRelationalRegistrar(), (Func<IServiceProvider, DbDataSource>)null!));
        ExpectThrow<ArgumentException>(() => builder.UsePostgres(_ => NpgsqlDataSource.Create(Postgres), string.Empty));
        // The deferred factory is checked when the provider is built, so the cast to NpgsqlDataSource runs there.
        ExpectThrow<ArgumentException>(
            () => new BilrostBuilder(new ServiceCollection())
                .UseRelational(new PostgresRelationalRegistrar(), _ => mysql)
                .Services.BuildServiceProvider()
                .GetRequiredService<IConnectionFactory>());
        ExpectThrow<NotSupportedException>(
            () => ((IBilrostRelationalRegistrar)new SqliteRelationalRegistrar())
                .Register(new ServiceCollection(), _ => mysql, "bilrost"));
    }

    [Test]
    public async Task MySqlConnectionFactory_Accepts_A_Data_Source()
    {
        using MySqlDataSource dataSource = new MySqlDataSourceBuilder(MySql).Build();
        var factory = new MySqlConnectionFactory(dataSource);
        await Assert.That(ReferenceEquals(factory.DataSource, dataSource)).IsTrue();
        ExpectThrow<ArgumentNullException>(() => new MySqlConnectionFactory((string)null!));
        ExpectThrow<ArgumentNullException>(() => new MySqlConnectionFactory((MySqlDataSource)null!));
    }

    [Test]
    public async Task UseMySql_Injects_A_Data_Source_Built_By_The_Caller()
    {
        using MySqlDataSource dataSource = new MySqlDataSourceBuilder(MySql).Build();
        using ServiceProvider provider = Build(x => x.UseMySql(dataSource, "batch"));

        // One pool: the injected source is the instance handed in, and the factory uses it.
        await Assert.That(ReferenceEquals(provider.GetRequiredService<MySqlDataSource>(), dataSource)).IsTrue();
        await Assert.That(ReferenceEquals(provider.GetRequiredService<DbDataSource>(), dataSource)).IsTrue();
        await Assert.That(provider.GetRequiredService<IConnectionFactory>().GetType().Name)
            .IsEqualTo(nameof(MySqlConnectionFactory));
        await Assert.That(provider.GetRequiredService<ISqlDialect>().SchemaName).IsEqualTo("batch");
        await Assert.That(ReferenceEquals(
            provider.GetRequiredService<IJobExplorer>(),
            provider.GetRequiredService<IJobRepository>())).IsTrue();
    }

    [Test]
    public async Task UseMySql_Resolves_A_Data_Source_When_The_Provider_Is_Built()
    {
        using MySqlDataSource mysql = new MySqlDataSourceBuilder(MySql).Build();
        var services = new ServiceCollection();
        services.AddSingleton<MySqlDataSource>(mysql);
        var builder = new BilrostBuilder(services);

        // The source is registered by the application, not by Bilrost: the factory pulls it at build time.
        builder.UseMySql(sp => sp.GetRequiredService<MySqlDataSource>(), "batch");

        using ServiceProvider provider = services.BuildServiceProvider();
        var factory = (MySqlConnectionFactory)provider.GetRequiredService<IConnectionFactory>();
        await Assert.That(ReferenceEquals(factory.DataSource, mysql)).IsTrue();
        await Assert.That(provider.GetRequiredService<ISqlDialect>().SchemaName).IsEqualTo("batch");
    }

    [Test]
    public async Task UseMariaDb_Shares_A_Data_Source_With_The_Application()
    {
        // MariaDB speaks the MySQL protocol, so the registrar is picked through the generic hook.
        using MySqlDataSource dataSource = new MySqlDataSourceBuilder(MySql).Build();
        using ServiceProvider provider = Build(
            x => x.UseRelational(new Bilrost.Data.MariaDb.MariaDbRelationalRegistrar(), dataSource, "batch"));

        await Assert.That(ReferenceEquals(provider.GetRequiredService<MySqlDataSource>(), dataSource)).IsTrue();
        await Assert.That(provider.GetRequiredService<IConnectionFactory>().GetType().Name)
            .IsEqualTo("MariaDbConnectionFactory");
        await Assert.That(provider.GetRequiredService<ISqlDialect>().SchemaName).IsEqualTo("batch");
    }

    [Test]
    public async Task MySql_Data_Source_Registration_Rejects_Missing_Arguments()
    {
        using MySqlDataSource mysql = new MySqlDataSourceBuilder(MySql).Build();
        using NpgsqlDataSource postgres = NpgsqlDataSource.Create(Postgres);
        var builder = new BilrostBuilder(new ServiceCollection());

        ExpectThrow<ArgumentNullException>(() => builder.UseMySql((MySqlDataSource)null!));
        ExpectThrow<ArgumentNullException>(() => builder.UseMySql((Func<IServiceProvider, MySqlDataSource>)null!));
        ExpectThrow<ArgumentException>(() => builder.UseMySql(mysql, string.Empty));
        ExpectThrow<ArgumentException>(() => builder.UseMariaDb((MySqlDataSource)null!));
        ExpectThrow<ArgumentException>(() => builder.UseMariaDb(mysql, string.Empty));
        // The deferred factory is checked when the provider is built, and a Postgres source is not a MySQL one.
        ExpectThrow<ArgumentException>(
            () => new BilrostBuilder(new ServiceCollection())
                .UseRelational(new MySqlRelationalRegistrar(), _ => postgres)
                .Services.BuildServiceProvider()
                .GetRequiredService<IConnectionFactory>());
        ExpectThrow<NotSupportedException>(
            () => ((IBilrostRelationalRegistrar)new SqliteRelationalRegistrar())
                .Register(new ServiceCollection(), mysql, "bilrost"));
    }

    [Test]
    public async Task UseMySql_Registers_A_Data_Source_For_The_Application_Too()
    {
        using ServiceProvider provider = Build(x => x.UseMySql(MySql));

        // The connection string path builds a pool and exposes it, so application code can share it.
        await Assert.That(provider.GetRequiredService<MySqlDataSource>()).IsNotNull();
        await Assert.That(((MySqlConnectionFactory)provider.GetRequiredService<IConnectionFactory>()).DataSource)
            .IsNotNull();
    }

    [Test]
    public async Task GetBatchConnectionString_Reads_The_Named_Connection_String()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:bilrost"] = Sqlite })
            .Build();

        string? captured = null;
        var services = new ServiceCollection();
        services.AddBilrost(configuration, x =>
        {
            captured = x.GetBatchConnectionString();
            x.UseSqlite(captured);
        });

        await Assert.That(captured).IsEqualTo(Sqlite);
        using ServiceProvider provider = services.BuildServiceProvider();
        await Assert.That(provider.GetRequiredService<IConnectionFactory>().GetType().Name)
            .IsEqualTo(nameof(SqliteConnectionFactory));

        ExpectThrow<InvalidOperationException>(
            () => new BilrostBuilder(new ServiceCollection()).GetBatchConnectionString("missing"));
    }

    [Test]
    public async Task InMemory_Store_Is_Healthy_And_The_Worker_Launches_The_Job()
    {
        CountJob.Written.Clear();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddBilrost(x => x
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
        await Assert.That(report.Entries["bilrost"].Status).IsEqualTo(HealthStatus.Healthy);
        await Assert.That(report.Entries["bilrost"].Description).Contains("reachable");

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
        string database = Path.Combine(Path.GetTempPath(), $"bilrost-reg-{Guid.NewGuid():N}.db");
        try
        {
            using ServiceProvider provider = Build(x => x
                .UseSqlite($"Data Source={database}")
                .EnsureSchemaOnStartup(true));

            List<IHostedService> hosted = [.. provider.GetRequiredService<IEnumerable<IHostedService>>()];
            BilrostSchemaInitializationService initializer = hosted
                .OfType<BilrostSchemaInitializationService>().First();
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
        string database = Path.Combine(Path.GetTempPath(), $"bilrost-worker-{Guid.NewGuid():N}.db");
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
            .OfType<BilrostSchemaInitializationService>().Count()).IsEqualTo(0);
    }

    static async Task AssertSchemaTables(string connectionString)
    {
        using var connection = new SqliteConnectionFactory(connectionString).GetConnection();
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT name FROM sqlite_master WHERE type='table' AND name LIKE 'bilrost_%' ORDER BY name";
        using var reader = await command.ExecuteReaderAsync();
        List<string> names = [];
        while (await reader.ReadAsync())
        {
            names.Add(reader.GetString(0));
        }

        await Assert.That(names.Count).IsEqualTo(7); // 6 batch tables + the counter table
        await Assert.That(names).Contains("bilrost_BATCH_JOB_INSTANCE");
    }
}