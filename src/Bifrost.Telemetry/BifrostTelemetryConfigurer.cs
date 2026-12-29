using Bifrost.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

namespace Bifrost.Telemetry;

/// <summary>
/// Implements the <see cref="IBifrostTelemetryConfigurer"/> hook declared by the DI module, so
/// <c>AddBifrost(x => x.AddTelemetry())</c> can activate the telemetry listener without the DI
/// assembly referencing this module (the dependency direction is Telemetry -> DI).
/// </summary>
public sealed class BifrostTelemetryConfigurer : IBifrostTelemetryConfigurer
{
    private readonly Action<BifrostTelemetryConfiguration>? _configure;

    public BifrostTelemetryConfigurer(Action<BifrostTelemetryConfiguration>? configure = null)
    {
        _configure = configure;
    }

    /// <summary>Registers the telemetry listener and its configuration options.</summary>
    public void Configure(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddBifrostTelemetry(_configure);
    }
}
