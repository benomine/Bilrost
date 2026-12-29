using Bifrost.Extensions.DependencyInjection;

using Microsoft.Extensions.DependencyInjection;

using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Bifrost.Telemetry;

/// <summary>
/// Registration extensions for Bifrost telemetry: a DI entry point that installs BCL
/// ActivityListener/MeterListener adapters (no OpenTelemetry required), and bridges
/// that add the Bifrost sources and meters to OpenTelemetry providers.
/// </summary>
public static class BifrostTelemetryExtensions
{
    /// <summary>Registers the Bifrost telemetry listener (singleton) and its configuration.</summary>
    public static IServiceCollection AddBifrostTelemetry(
        this IServiceCollection services, Action<BifrostTelemetryConfiguration>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        // Register the options so that AddBifrostTelemetry() without a configure action
        // still resolves BifrostTelemetryListener with the default names.
        services.AddOptions<BifrostTelemetryConfiguration>();
        if (configure is not null)
        {
            services.Configure(configure);
        }

        // Instance registration: BifrostBuilder.AddTelemetry() picks the configurer from the
        // service descriptors, with no reflection.
        services.AddSingleton<IBifrostTelemetryConfigurer>(new BifrostTelemetryConfigurer(configure));
        services.AddSingleton<BifrostTelemetryListener>();
        return services;
    }

    /// <summary>Adds the Bifrost activity sources (engine, data, IO) to a tracer provider.</summary>
    public static TracerProviderBuilder AddBifrostInstrumentation(this TracerProviderBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddSource(
            BifrostTelemetryOptions.ActivitySourceName,
            BifrostTelemetryOptions.DataActivitySourceName,
            BifrostTelemetryOptions.CsvActivitySourceName,
            BifrostTelemetryOptions.ExcelActivitySourceName,
            BifrostTelemetryOptions.FixedWidthActivitySourceName);
    }

    /// <summary>Adds the Bifrost meter to a meter provider.</summary>
    public static MeterProviderBuilder AddBifrostMeters(this MeterProviderBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddMeter(BifrostTelemetryOptions.MeterName);
    }
}