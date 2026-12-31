using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Bilrost.Extensions.DependencyInjection;

/// <summary>
/// Registration entry points: <c>services.AddBilrost(x => x.UseInMemory().AddJobWorker&lt;MyJob&gt;())</c>.
/// The <see cref="IConfiguration"/> overload exposes configuration to the builder so connection
/// strings can be read by name through <see cref="GetBatchConnectionString"/>.
/// </summary>
public static class BilrostServiceCollectionExtensions
{
    /// <summary>Configures Bilrost on a service collection.</summary>
    public static IServiceCollection AddBilrost(this IServiceCollection services, Action<BilrostBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new BilrostBuilder(services);
        configure(builder);
        builder.Finish();
        return services;
    }

    /// <summary>Configures Bilrost with configuration access for named connection strings.</summary>
    public static IServiceCollection AddBilrost(
        this IServiceCollection services, IConfiguration configuration, Action<BilrostBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new BilrostBuilder(services, configuration);
        configure(builder);
        builder.Finish();
        return services;
    }

    /// <summary>Reads the connection string named <paramref name="connectionName"/> (default key <c>bilrost</c>).</summary>
    public static string GetBatchConnectionString(this BilrostBuilder builder, string connectionName = "bilrost")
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