using Bilrost.Aspire.Hosting;

namespace Bilrost.Aspire.Hosting.Tests;

/// <summary>
/// Tests for the AppHost SQLite resource: database path, connection-string expression,
/// environment variable injected into the service, manifest properties, and argument guards.
/// Constructing a DistributedApplicationBuilder in a unit test is avoided because the DCP
/// host connects to the network and the test never terminates. This class is serialized.
/// </summary>
[NotInParallel]
public class AspireHostingTests
{
    const string DatabasePath = @"C:\apphost\bilrost-data\bilrost.db";

    [Test]
    public async Task BilrostSqliteResource_Exposes_The_Database_Path()
    {
        var resource = new BilrostSqliteResource("bilrost", DatabasePath);

        await Assert.That(resource.Name).IsEqualTo("bilrost");
        await Assert.That(resource.DatabasePath).IsEqualTo(DatabasePath);
        await Assert.That(resource.ResourceTypeDisplayName).IsEqualTo("Bilrost SQLite");
    }

    [Test]
    public async Task BilrostSqliteResource_Builds_A_Data_Source_Connection_String()
    {
        var resource = new BilrostSqliteResource("bilrost", DatabasePath);

        var connectionString = await resource.GetConnectionStringAsync(CancellationToken.None);

        await Assert.That(connectionString).IsEqualTo($"Data Source={DatabasePath}");
    }

    [Test]
    public async Task BilrostSqliteResource_Uses_The_ConnectionStrings_Environment_Variable()
    {
        var resource = new BilrostSqliteResource("bilrost", DatabasePath);

        await Assert.That(resource.ConnectionStringEnvironmentVariable)
            .IsEqualTo("ConnectionStrings__bilrost");
    }

    [Test]
    public async Task BilrostSqliteResource_Publishes_The_Manifest_Properties()
    {
        var resource = new BilrostSqliteResource("bilrost", DatabasePath);

        var properties = resource.GetConnectionProperties().ToList();

        await Assert.That(properties.Count).IsEqualTo(2);
        await Assert.That(properties[0].Key).IsEqualTo("provider");
        // The value is a ReferenceExpression: assert its format, not its resolved value.
        await Assert.That(properties[0].Value.Format).IsEqualTo("sqlite");
        await Assert.That(properties[1].Key).IsEqualTo("database");
        await Assert.That(properties[1].Value.Format).IsEqualTo(DatabasePath);
    }

    [Test]
    public void BilrostSqliteResource_Guards_Reject_Null_And_Empty_Arguments()
    {
        // The Resource base class validates the name (ThrowIfNullOrWhiteSpace).
        AssertThrows<ArgumentException>(() => new BilrostSqliteResource(null!, DatabasePath));
        AssertThrows<ArgumentException>(() => new BilrostSqliteResource("", DatabasePath));
        AssertThrows<ArgumentNullException>(() => new BilrostSqliteResource("bilrost", null!));
        AssertThrows<ArgumentException>(() => new BilrostSqliteResource("bilrost", ""));
    }

    /// <summary>Guard helper: this test suite does not use TUnit's Throws API.</summary>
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