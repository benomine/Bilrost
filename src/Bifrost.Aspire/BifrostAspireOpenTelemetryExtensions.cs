using Bifrost.Telemetry;
using OpenTelemetry;

namespace Bifrost.Aspire;

/// <summary>
/// Bridges Bifrost activity sources and meters into the OpenTelemetry builder an Aspire service
/// configures. Aspire already sets up the exporters; these calls make the Bifrost sources visible
/// to them.
/// <code>
/// builder.Services.AddOpenTelemetry().WithBifrostTelemetry();
/// </code>
/// </summary>
public static class BifrostAspireOpenTelemetryExtensions
{
    /// <summary>Adds the Bifrost engine, data and IO activity sources to tracing.</summary>
    public static OpenTelemetryBuilder WithBifrostTracing(this OpenTelemetryBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithTracing(tracer => tracer.AddBifrostInstrumentation());
    }

    /// <summary>Adds the Bifrost meter (counters and histograms) to metrics.</summary>
    public static OpenTelemetryBuilder WithBifrostMetrics(this OpenTelemetryBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithMetrics(meter => meter.AddBifrostMeters());
    }

    /// <summary>Adds both Bifrost tracing and Bifrost metrics.</summary>
    public static OpenTelemetryBuilder WithBifrostTelemetry(this OpenTelemetryBuilder builder)
        => builder.WithBifrostTracing().WithBifrostMetrics();
}
