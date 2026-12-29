using Aspire.Hosting.ApplicationModel;

namespace Bifrost.Aspire.Hosting;

/// <summary>
/// An Aspire resource that exposes a SQLite database file as a connection string
/// (<c>Data Source=path</c>). SQLite has no server, so the resource publishes a shared file
/// path that the AppHost creates ahead of the run; services get it through
/// <c>WithReference</c> and Bifrost opens it with its own connection factory.
/// </summary>
public sealed class BifrostSqliteResource : Resource, IResourceWithConnectionString
{
    /// <summary>Creates the resource for a database file.</summary>
    public BifrostSqliteResource(string name, string databasePath) : base(name)
    {
        ArgumentException.ThrowIfNullOrEmpty(databasePath);
        DatabasePath = databasePath;
    }

    /// <summary>Absolute path of the SQLite database file.</summary>
    public string DatabasePath { get; }

    /// <summary>The connection string expression: <c>Data Source=path</c>.</summary>
    public ReferenceExpression ConnectionStringExpression =>
        ReferenceExpression.Create($"Data Source={DatabasePath}");

    /// <summary>Configuration key the AppHost injects the connection string into.</summary>
    public string ConnectionStringEnvironmentVariable => $"ConnectionStrings__{Name}";

    /// <summary>Connection properties the AppHost exposes (provider, file path).</summary>
    public IEnumerable<KeyValuePair<string, ReferenceExpression>> GetConnectionProperties()
        => [
            new("provider", ReferenceExpression.Create($"sqlite")),
            new("database", ReferenceExpression.Create($"{DatabasePath}")),
        ];

    /// <summary>Resolves the connection string, which is a plain file path.</summary>
    public ValueTask<string?> GetConnectionStringAsync(CancellationToken cancellationToken = default)
        => ValueTask.FromResult((string?)$"Data Source={DatabasePath}");

    /// <summary>Display name shown in the Aspire dashboard.</summary>
    public override string ResourceTypeDisplayName => "Bifrost SQLite";
}
