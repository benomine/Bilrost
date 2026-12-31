using Bilrost.Extensions.DependencyInjection;

using Microsoft.Extensions.DependencyInjection;

using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Bilrost.Telemetry;

/// <summary>
/// Registration extensions for Bilrost telemetry: a DI entry point that installs BCL
/// ActivityListener/MeterListener adapters (no OpenTelemetry required), and bridges
/// that add the Bilrost sources and meters to OpenTelemetry providers.
/// </summary>
public static class BilrostTelemetryExtensions
{
    /// <summary>Registers the Bilrost telemetry listener (singleton) and its configuration.</summary>
    public static IServiceCollection AddBilrostTelemetry(
        this IServiceCollection services, Action<BilrostTelemetryConfiguration>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        // Register the options so that AddBilrostTelemetry() without a configure action
        // still resolves BilrostTelemetryListener with the default names.
        services.AddOptions<BilrostTelemetryConfiguration>();
        if (configure is not null)
        {
            services.Configure(configure);
        }

        // Instance registration: BilrostBuilder.AddTelemetry() picks the configurer from the
        // service descriptors, with no reflection.
        services.AddSingleton<IBilrostTelemetryConfigurer>(new BilrostTelemetryConfigurer(configure));
        services.AddSingleton<BilrostTelemetryListener>();
        return services;
    }

    /// <summary>Adds the Bilrost activity sources (engine, data, IO) to a tracer provider.</summary>
    public static TracerProviderBuilder AddBilrostInstrumentation(this TracerProviderBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddSource(
            BilrostTelemetryOptions.ActivitySourceName,
            BilrostTelemetryOptions.DataActivitySourceName,
            BilrostTelemetryOptions.CsvActivitySourceName,
            BilrostTelemetryOptions.ExcelActivitySourceName,
            BilrostTelemetryOptions.FixedWidthActivitySourceName);
    }

    /// <summary>Adds the Bilrost meter to a meter provider.</summary>
    public static MeterProviderBuilder AddBilrostMeters(this MeterProviderBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddMeter(BilrostTelemetryOptions.MeterName);
    }
}