# Telemetry

Bilrost emits tracing and metrics through the .NET `ActivitySource` and `Meter` APIs. Core
instrumentation is at job, step, and chunk boundaries; it does not add an OpenTelemetry dependency to
the core processing loop.

## Register telemetry

Enable the Bilrost telemetry integration in the host:

```csharp
builder.Services.AddBilrost(options => options
    .UseInMemory()
    .AddJob<ImportJob>()
    .AddTelemetry());
```

Connect Bilrost instrumentation to OpenTelemetry when configuring tracing and metrics:

```csharp
builder.Services.AddOpenTelemetry()
    .WithTracing(tracing => tracing.AddBilrostInstrumentation())
    .WithMetrics(metrics => metrics.AddBilrostMeters());
```

## Instruments

The `ActivitySource` is named `Bilrost` and emits:

- `bilrost.job`
- `bilrost.step`
- `bilrost.chunk`

The `Meter` is named `Bilrost` and includes:

- `bilrost.items.read`
- `bilrost.items.written`
- `bilrost.items.filtered`
- `bilrost.items.skipped`
- `bilrost.chunks.committed`
- `bilrost.step.duration`
- `bilrost.job.duration`

Export and retention are controlled by the OpenTelemetry providers and backends configured by the
application.
