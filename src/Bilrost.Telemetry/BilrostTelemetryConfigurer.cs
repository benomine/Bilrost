using Bilrost.Extensions.DependencyInjection;

using Microsoft.Extensions.DependencyInjection;

namespace Bilrost.Telemetry;

/// <summary>
/// Implements the <see cref="IBilrostTelemetryConfigurer"/> hook declared by the DI module, so
/// <c>AddBilrost(x => x.AddTelemetry())</c> can activate the telemetry listener without the DI
/// assembly referencing this module (the dependency direction is Telemetry -> DI).
/// </summary>
public sealed class BilrostTelemetryConfigurer : IBilrostTelemetryConfigurer
{
    private readonly Action<BilrostTelemetryConfiguration>? _configure;

    public BilrostTelemetryConfigurer(Action<BilrostTelemetryConfiguration>? configure = null)
    {
        _configure = configure;
    }

    /// <summary>Registers the telemetry listener and its configuration options.</summary>
    public void Configure(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddBilrostTelemetry(_configure);
    }
}