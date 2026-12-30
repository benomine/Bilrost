using Bifrost.Aspire.Hosting;

namespace Bifrost.Core.Tests;

/// <summary>
/// Tests de la ressource SQLite de l'AppHost : chemin de la base, expression de
/// connection string, variable d'environnement injectée dans le service, propriétés
/// de manifeste, et les gardes d'arguments.
/// Construire un DistributedApplicationBuilder dans un test unitaire est exclu :
/// le hôte DCP se branche sur le réseau et le test ne termine jamais.
/// La classe est sérialisée.
/// </summary>
[NotInParallel]
public class AspireHostingTests
{
    const string DatabasePath = @"C:\apphost\bifrost-data\bifrost.db";

    [Test]
    public async Task BifrostSqliteResource_Exposes_The_Database_Path()
    {
        var resource = new BifrostSqliteResource("bifrost", DatabasePath);

        await Assert.That(resource.Name).IsEqualTo("bifrost");
        await Assert.That(resource.DatabasePath).IsEqualTo(DatabasePath);
        await Assert.That(resource.ResourceTypeDisplayName).IsEqualTo("Bifrost SQLite");
    }

    [Test]
    public async Task BifrostSqliteResource_Builds_A_Data_Source_Connection_String()
    {
        var resource = new BifrostSqliteResource("bifrost", DatabasePath);

        var connectionString = await resource.GetConnectionStringAsync(CancellationToken.None);

        await Assert.That(connectionString).IsEqualTo($"Data Source={DatabasePath}");
    }

    [Test]
    public async Task BifrostSqliteResource_Uses_The_ConnectionStrings_Environment_Variable()
    {
        var resource = new BifrostSqliteResource("bifrost", DatabasePath);

        await Assert.That(resource.ConnectionStringEnvironmentVariable)
            .IsEqualTo("ConnectionStrings__bifrost");
    }

    [Test]
    public async Task BifrostSqliteResource_Publishes_The_Manifest_Properties()
    {
        var resource = new BifrostSqliteResource("bifrost", DatabasePath);

        var properties = resource.GetConnectionProperties().ToList();

        await Assert.That(properties.Count).IsEqualTo(2);
        await Assert.That(properties[0].Key).IsEqualTo("provider");
        // La valeur est une ReferenceExpression : on lit son format, pas sa valeur résolue.
        await Assert.That(properties[0].Value.Format).IsEqualTo("sqlite");
        await Assert.That(properties[1].Key).IsEqualTo("database");
        await Assert.That(properties[1].Value.Format).IsEqualTo(DatabasePath);
    }

    [Test]
    public void BifrostSqliteResource_Guards_Reject_Null_And_Empty_Arguments()
    {
        // Le nom est validé par la classe Resource (ThrowIfNullOrWhiteSpace).
        AssertThrows<ArgumentException>(() => new BifrostSqliteResource(null!, DatabasePath));
        AssertThrows<ArgumentException>(() => new BifrostSqliteResource("", DatabasePath));
        AssertThrows<ArgumentNullException>(() => new BifrostSqliteResource("bifrost", null!));
        AssertThrows<ArgumentException>(() => new BifrostSqliteResource("bifrost", ""));
    }

    /// <summary>Utilitaire de garde : la suite n'utilise pas l'API Throws de TUnit.</summary>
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