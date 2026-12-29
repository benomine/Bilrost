using Bifrost.Testing;

using TUnit.Core;

namespace Bifrost.Integration.Tests;

/// <summary>
/// Provider coverage: the same relational contract is verified against every out-of-the-box
/// dialect. Tests skip cleanly when no container engine (Podman / Docker) is reachable, so
/// the suite stays green on machines without Testcontainers support.
/// </summary>
public class ProviderTests
{
    [Test]
    [ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
    [NotInParallel]
    public async Task Postgres_Completes_Persists_And_Skips_On_Replay(PostgresFixture fixture)
    {
        Skip.When(!fixture.Available, "PostgreSQL container unavailable: no podman/docker engine.");
        await RelationalSemantics.RunAndReplayAsync(fixture.Harness, 200);
    }

    [Test]
    [ClassDataSource<MssqlFixture>(Shared = SharedType.PerTestSession)]
    [NotInParallel]
    public async Task Mssql_Completes_Persists_And_Skips_On_Replay(MssqlFixture fixture)
    {
        Skip.When(!fixture.Available, "MSSQL container unavailable: no podman/docker engine.");
        await RelationalSemantics.RunAndReplayAsync(fixture.Harness, 300);
    }

    [Test]
    [ClassDataSource<MySqlFixture>(Shared = SharedType.PerTestSession)]
    [NotInParallel]
    public async Task MySql_Completes_Persists_And_Skips_On_Replay(MySqlFixture fixture)
    {
        Skip.When(!fixture.Available, "MySQL container unavailable: no podman/docker engine.");
        await RelationalSemantics.RunAndReplayAsync(fixture.Harness, 400);
    }

    [Test]
    [ClassDataSource<MariaDbFixture>(Shared = SharedType.PerTestSession)]
    [NotInParallel]
    public async Task MariaDb_Completes_Persists_And_Skips_On_Replay(MariaDbFixture fixture)
    {
        Skip.When(!fixture.Available, "MariaDB container unavailable: no podman/docker engine.");
        await RelationalSemantics.RunAndReplayAsync(fixture.Harness, 500);
    }
}