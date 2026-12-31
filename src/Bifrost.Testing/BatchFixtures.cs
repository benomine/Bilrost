using Bifrost.Data.MariaDb;
using Bifrost.Data.MySql;
using Bifrost.Data.Postgres;
using Bifrost.Data.Sqlite;
using Bifrost.Data.SqlServer;

using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;

using Microsoft.Data.Sqlite;

using Testcontainers.MariaDb;
using Testcontainers.MsSql;
using Testcontainers.MySql;
using Testcontainers.PostgreSql;

using TUnit.Core.Interfaces;

namespace Bifrost.Testing;

/// <summary>Shared schema name for every relational test fixture.</summary>
public static class BatchTestSchema
{
    /// <summary>Isolated schema so tests never touch a production batch schema.</summary>
    public const string Name = "bifrost_test";
}

/// <summary>
/// Environment variables holding provider connection strings for an externally started database
/// (a podman/docker container, a CI service container, or a local server). When set, fixtures
/// use that connection instead of starting a Testcontainers container.
/// </summary>
public static class BifrostTestConnections
{
    /// <summary>Variable name for PostgreSQL (<c>Server=...;Database=...;User Id=...;Password=...</c>).</summary>
    public const string Postgres = "BIFROST_TEST_POSTGRES";

    /// <summary>Variable name for SQL Server (<c>Server=...,port;Database=...;User Id=...;Password=...</c>).</summary>
    public const string Mssql = "BIFROST_TEST_MSSQL";

    /// <summary>Variable name for MySQL (<c>Server=...;Port=...;Database=...;User ID=...;Password=...</c>).</summary>
    public const string MySql = "BIFROST_TEST_MYSQL";

    /// <summary>Variable name for MariaDB, same shape as MySQL.</summary>
    public const string MariaDb = "BIFROST_TEST_MARIADB";

    /// <summary>Returns the trimmed connection string, or null when the variable is unset.</summary>
    public static string? Lookup(string name)
    {
        string? value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>Extends the Testcontainers wait timeout for cold starts on a slow machine.</summary>
    public static void ApplySlowMachineDefaults()
    {
        TestcontainersSettings.WaitStrategyTimeout = TimeSpan.FromMinutes(3);
    }
}

/// <summary>In-memory harness fixture: no database, no container engine.</summary>
public sealed class InMemoryFixture : IBatchFixture, IAsyncInitializer, IAsyncDisposable
{
    /// <inheritdoc/>
    public bool Available => true;

    /// <summary>The in-memory harness; jobs are registered through <c>Harness.RegisterJob</c>.</summary>
    public BatchHarness Harness { get; private set; } = null!;

    /// <inheritdoc/>
    public Task InitializeAsync()
    {
        Harness = BatchHarness.InMemory();
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Harness is not null)
        {
            await Harness.DisposeAsync();
        }
    }
}

/// <summary>SQLite file fixture: one database file per fixture instance, schema prefix convention.</summary>
public sealed class SqliteFileFixture : IBatchFixture, IAsyncInitializer, IAsyncDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "bifrost-testing", Guid.NewGuid().ToString("N") + ".db");

    /// <inheritdoc/>
    public bool Available => true;

    /// <summary>Path of the SQLite file backing the harness.</summary>
    public string DatabasePath => _path;

    /// <summary>Connection string of the harness.</summary>
    public string ConnectionString => $"Data Source={_path}";

    /// <inheritdoc/>
    public BatchHarness Harness { get; private set; } = null!;

    /// <inheritdoc/>
    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        Harness = BatchHarness.Relational<SqliteRelationalRegistrar>(ConnectionString, BatchTestSchema.Name);
        await Harness.EnsureSchemaAsync();
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Harness is not null)
        {
            await Harness.DisposeAsync();
        }

        // SQLite keeps pooled connections open on the file; clear the pool before deleting.
        SqliteConnection.ClearAllPools();

        if (File.Exists(_path))
        {
            File.Delete(_path);
        }
    }
}

/// <summary>PostgreSQL fixture: Testcontainers container, or the connection from BIFROST_TEST_POSTGRES.</summary>
public sealed class PostgresFixture : IBatchFixture, IAsyncInitializer, IAsyncDisposable
{
    private PostgreSqlContainer? _container;
    private readonly string? _external = BifrostTestConnections.Lookup(BifrostTestConnections.Postgres);

    /// <inheritdoc/>
    public bool Available { get; private set; }

    /// <summary>Connection string of the running database (Npgsql form).</summary>
    public string ConnectionString => _external
        ?? _container?.GetConnectionString()
        ?? throw new InvalidOperationException("PostgreSQL container is not running.");

    /// <inheritdoc/>
    public BatchHarness Harness { get; private set; } = null!;

    /// <inheritdoc/>
    public async Task InitializeAsync()
    {
        if (_external is not null)
        {
            Available = true;
            Harness = BatchHarness.Relational<PostgresRelationalRegistrar>(_external, BatchTestSchema.Name);
            await Harness.EnsureSchemaAsync();
            return;
        }

        if (!ContainerEngine.IsAvailable)
        {
            return;
        }

        try
        {
            BifrostTestConnections.ApplySlowMachineDefaults();
            _container = new PostgreSqlBuilder("postgres:18-alpine")
                .WithDatabase("bifrost")
                .WithUsername("postgres")
                .WithPassword("postgres")
                .Build();
            await _container.StartAsync();
        }
        catch (DockerUnavailableException)
        {
            // Engine CLI is present but the Testcontainers endpoint is unreachable: stay unavailable.
            _container = null;
            return;
        }

        Available = true;
        Harness = BatchHarness.Relational<PostgresRelationalRegistrar>(ConnectionString, BatchTestSchema.Name);
        await Harness.EnsureSchemaAsync();
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Harness is not null)
        {
            await Harness.DisposeAsync();
        }

        if (_container is not null)
        {
            await _container.StopAsync();
            await _container.DisposeAsync();
        }
    }
}

/// <summary>SQL Server fixture: Testcontainers container, or the connection from BIFROST_TEST_MSSQL.</summary>
public sealed class MssqlFixture : IBatchFixture, IAsyncInitializer, IAsyncDisposable
{
    private MsSqlContainer? _container;
    private readonly string? _external = BifrostTestConnections.Lookup(BifrostTestConnections.Mssql);

    /// <inheritdoc/>
    public bool Available { get; private set; }

    /// <summary>Connection string of the running database (SqlClient form).</summary>
    public string ConnectionString => _external
        ?? _container?.GetConnectionString()
        ?? throw new InvalidOperationException("MSSQL container is not running.");

    /// <inheritdoc/>
    public BatchHarness Harness { get; private set; } = null!;

    /// <inheritdoc/>
    public async Task InitializeAsync()
    {
        if (_external is not null)
        {
            Available = true;
            Harness = BatchHarness.Relational<SqlServerRelationalRegistrar>(_external, BatchTestSchema.Name);
            await Harness.EnsureSchemaAsync();
            return;
        }

        if (!ContainerEngine.IsAvailable)
        {
            return;
        }

        try
        {
            BifrostTestConnections.ApplySlowMachineDefaults();
            _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest")
                .WithEnvironment("ACCEPT_EULA", "Y")
                .WithDatabase("bifrost")
                .WithPassword("Bifrost!Test1")
                .Build();
            await _container.StartAsync();
        }
        catch (DockerUnavailableException)
        {
            _container = null;
            return;
        }

        Available = true;
        Harness = BatchHarness.Relational<SqlServerRelationalRegistrar>(ConnectionString, BatchTestSchema.Name);
        await Harness.EnsureSchemaAsync();
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Harness is not null)
        {
            await Harness.DisposeAsync();
        }

        if (_container is not null)
        {
            await _container.StopAsync();
            await _container.DisposeAsync();
        }
    }
}

/// <summary>MySQL fixture (mysql image, BIFROST_TEST_MYSQL).</summary>
public sealed class MySqlFixture : IBatchFixture, IAsyncInitializer, IAsyncDisposable
{
    private MySqlContainer? _container;
    private readonly string? _external = BifrostTestConnections.Lookup(BifrostTestConnections.MariaDb);

    /// <inheritdoc/>
    public bool Available { get; private set; }

    /// <summary>Connection string of the running database (MySqlConnector form).</summary>
    public string ConnectionString => _external
        ?? _container?.GetConnectionString()
        ?? throw new InvalidOperationException("MySQL container is not running.");

    /// <inheritdoc/>
    public BatchHarness Harness { get; private set; } = null!;

    /// <inheritdoc/>
    public async Task InitializeAsync()
    {
        if (_external is not null)
        {
            Available = true;
            Harness = BatchHarness.Relational<MySqlRelationalRegistrar>(_external, BatchTestSchema.Name);
            await Harness.EnsureSchemaAsync();
            return;
        }

        if (!ContainerEngine.IsAvailable)
        {
            return;
        }

        try
        {
            BifrostTestConnections.ApplySlowMachineDefaults();
            _container = new MySqlBuilder("mysql:8.4")
                .WithEnvironment("MYSQL_DATABASE", "bifrost")
                .WithEnvironment("MYSQL_USER", "bifrost")
                .WithEnvironment("MYSQL_PASSWORD", "Bifrost!Test1")
                .WithEnvironment("MYSQL_ROOT_PASSWORD", "root")
                .Build();
            await _container.StartAsync();
        }
        catch (DockerUnavailableException)
        {
            _container = null;
            return;
        }

        Available = true;
        Harness = BatchHarness.Relational<MySqlRelationalRegistrar>(ConnectionString, BatchTestSchema.Name);
        await Harness.EnsureSchemaAsync();
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Harness is not null)
        {
            await Harness.DisposeAsync();
        }

        if (_container is not null)
        {
            await _container.StopAsync();
            await _container.DisposeAsync();
        }
    }
}

/// <summary>MariaDB fixture (mariadb image, BIFROST_TEST_MARIADB).</summary>
public sealed class MariaDbFixture : IBatchFixture, IAsyncInitializer, IAsyncDisposable
{
    private MariaDbContainer? _container;
    private readonly string? _external = BifrostTestConnections.Lookup(BifrostTestConnections.MariaDb);

    /// <inheritdoc/>
    public bool Available { get; private set; }

    /// <summary>Connection string of the running database (MySqlConnector form).</summary>
    public string ConnectionString => _external
        ?? _container?.GetConnectionString()
        ?? throw new InvalidOperationException("MariaDb container is not running.");

    /// <inheritdoc/>
    public BatchHarness Harness { get; private set; } = null!;

    /// <inheritdoc/>
    public async Task InitializeAsync()
    {
        if (_external is not null)
        {
            Available = true;
            Harness = BatchHarness.Relational<MariaDbRelationalRegistrar>(_external, BatchTestSchema.Name);
            await Harness.EnsureSchemaAsync();
            return;
        }

        if (!ContainerEngine.IsAvailable)
        {
            return;
        }

        try
        {
            BifrostTestConnections.ApplySlowMachineDefaults();
            _container = new MariaDbBuilder("mariadb:11.4")
                .WithEnvironment("MARIADB_DATABASE", "bifrost")
                .WithEnvironment("MARIADB_USER", "bifrost")
                .WithEnvironment("MARIADB_PASSWORD", "Bifrost!Test1")
                .WithEnvironment("MARIADB_ROOT_PASSWORD", "root")
                .Build();
            await _container.StartAsync();
        }
        catch (DockerUnavailableException)
        {
            _container = null;
            return;
        }

        Available = true;
        Harness = BatchHarness.Relational<MariaDbRelationalRegistrar>(ConnectionString, BatchTestSchema.Name);
        await Harness.EnsureSchemaAsync();
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Harness is not null)
        {
            await Harness.DisposeAsync();
        }

        if (_container is not null)
        {
            await _container.StopAsync();
            await _container.DisposeAsync();
        }
    }
}