using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Bilrost.Extensions.DependencyInjection;

/// <summary>
/// Host-level entry points for console and ASP.NET applications:
/// <c>builder.AddBilrost(x => ...)</c> on <c>HostApplicationBuilder</c>, and
/// <c>services.AddBilrostJobWorker&lt;MyJob&gt;()</c> for a standalone worker registration.
/// </summary>
public static class BilrostHostExtensions
{
    /// <summary>Configures Bilrost on a host builder, wiring its configuration to the builder.</summary>
    public static BilrostBuilder AddBilrost(this HostApplicationBuilder host, Action<BilrostBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new BilrostBuilder(host.Services, host.Configuration);
        configure(builder);
        builder.Finish();
        return builder;
    }

    /// <summary>Registers a job and its hosted launcher without the full builder flow.</summary>
    public static IServiceCollection AddBilrostJobWorker<TJob>(
        this IServiceCollection services, string? parameters = null, bool runOnStartup = true)
        where TJob : class, IJob
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton<TJob>();
        services.AddSingleton<IJob>(sp => sp.GetRequiredService<TJob>());
        services.AddHostedService<BilrostJobWorker<TJob>>(
            sp => new BilrostJobWorker<TJob>(
                sp.GetRequiredService<IJobLauncher>(), sp.GetRequiredService<TJob>(), parameters, runOnStartup));
        return services;
    }
}