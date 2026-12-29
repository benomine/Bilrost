using Microsoft.Extensions.DependencyInjection;

namespace Bifrost.Extensions.DependencyInjection;

/// <summary>
/// Hook implemented by the <c>Bifrost.Telemetry</c> module. <c>BifrostBuilder.AddTelemetry()</c>
/// resolves a registered instance and calls it, so the dependency direction stays
/// Telemetry -> DI (never DI -> Telemetry) and no reflection is involved.
/// </summary>
public interface IBifrostTelemetryConfigurer
{
    /// <summary>Registers the telemetry listener, its options, and any source wiring.</summary>
    void Configure(IServiceCollection services);
}
