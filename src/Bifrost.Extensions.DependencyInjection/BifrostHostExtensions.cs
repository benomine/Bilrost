using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Bifrost.Extensions.DependencyInjection;

/// <summary>
/// Host-level entry points for console and ASP.NET applications:
/// <c>builder.AddBifrost(x => ...)</c> on <c>HostApplicationBuilder</c>, and
/// <c>services.AddBifrostJobWorker&lt;MyJob&gt;()</c> for a standalone worker registration.
/// </summary>
public static class BifrostHostExtensions
{
    /// <summary>Configures Bifrost on a host builder, wiring its configuration to the builder.</summary>
    public static BifrostBuilder AddBifrost(this HostApplicationBuilder host, Action<BifrostBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new BifrostBuilder(host.Services, host.Configuration);
        configure(builder);
        builder.Finish();
        return builder;
    }

    /// <summary>Registers a job and its hosted launcher without the full builder flow.</summary>
    public static IServiceCollection AddBifrostJobWorker<TJob>(
        this IServiceCollection services, string? parameters = null, bool runOnStartup = true)
        where TJob : class, IJob
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton<TJob>();
        services.AddSingleton<IJob>(sp => sp.GetRequiredService<TJob>());
        services.AddHostedService<BifrostJobWorker<TJob>>(
            sp => new BifrostJobWorker<TJob>(
                sp.GetRequiredService<IJobLauncher>(), sp.GetRequiredService<TJob>(), parameters, runOnStartup));
        return services;
    }
}
