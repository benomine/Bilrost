using Bilrost.Telemetry;

using OpenTelemetry;

namespace Bilrost.Aspire;

/// <summary>
/// Bridges Bilrost activity sources and meters into the OpenTelemetry builder an Aspire service
/// configures. Aspire already sets up the exporters; these calls make the Bilrost sources visible
/// to them.
/// <code>
/// builder.Services.AddOpenTelemetry().WithBilrostTelemetry();
/// </code>
/// </summary>
public static class BilrostAspireOpenTelemetryExtensions
{
    /// <summary>Adds the Bilrost engine, data and IO activity sources to tracing.</summary>
    public static OpenTelemetryBuilder WithBilrostTracing(this OpenTelemetryBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithTracing(tracer => tracer.AddBilrostInstrumentation());
    }

    /// <summary>Adds the Bilrost meter (counters and histograms) to metrics.</summary>
    public static OpenTelemetryBuilder WithBilrostMetrics(this OpenTelemetryBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithMetrics(meter => meter.AddBilrostMeters());
    }

    /// <summary>Adds both Bilrost tracing and Bilrost metrics.</summary>
    public static OpenTelemetryBuilder WithBilrostTelemetry(this OpenTelemetryBuilder builder)
        => builder.WithBilrostTracing().WithBilrostMetrics();
}