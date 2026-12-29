using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Bifrost.Extensions.DependencyInjection;

/// <summary>
/// Registration entry points: <c>services.AddBifrost(x => x.UseInMemory().AddJobWorker&lt;MyJob&gt;())</c>.
/// The <see cref="IConfiguration"/> overload exposes configuration to the builder so connection
/// strings can be read by name through <see cref="GetBatchConnectionString"/>.
/// </summary>
public static class BifrostServiceCollectionExtensions
{
    /// <summary>Configures Bifrost on a service collection.</summary>
    public static IServiceCollection AddBifrost(this IServiceCollection services, Action<BifrostBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new BifrostBuilder(services);
        configure(builder);
        builder.Finish();
        return services;
    }

    /// <summary>Configures Bifrost with configuration access for named connection strings.</summary>
    public static IServiceCollection AddBifrost(
        this IServiceCollection services, IConfiguration configuration, Action<BifrostBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new BifrostBuilder(services, configuration);
        configure(builder);
        builder.Finish();
        return services;
    }

    /// <summary>Reads the connection string named <paramref name="connectionName"/> (default key <c>bifrost</c>).</summary>
    public static string GetBatchConnectionString(this BifrostBuilder builder, string connectionName = "bifrost")
    {
        ArgumentNullException.ThrowIfNull(builder);
        string? connectionString = builder.Configuration?.GetConnectionString(connectionName);
        if (string.IsNullOrEmpty(connectionString))
        {
            throw new InvalidOperationException(
                $"No connection string named '{connectionName}' was found in configuration.");
        }

        return connectionString;
    }
}
