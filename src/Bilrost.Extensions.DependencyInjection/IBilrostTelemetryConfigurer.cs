using Microsoft.Extensions.DependencyInjection;

namespace Bilrost.Extensions.DependencyInjection;

/// <summary>
/// Hook implemented by the <c>Bilrost.Telemetry</c> module. <c>BilrostBuilder.AddTelemetry()</c>
/// resolves a registered instance and calls it, so the dependency direction stays
/// Telemetry -> DI (never DI -> Telemetry) and no reflection is involved.
/// </summary>
public interface IBilrostTelemetryConfigurer
{
    /// <summary>Registers the telemetry listener, its options, and any source wiring.</summary>
    void Configure(IServiceCollection services);
}