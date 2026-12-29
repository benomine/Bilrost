# Telemetry

Bifrost emits tracing and metrics through the .NET `ActivitySource` and `Meter` APIs. Core
instrumentation is at job, step, and chunk boundaries; it does not add an OpenTelemetry dependency to
the core processing loop.

## Register telemetry

Enable the Bifrost telemetry integration in the host:

```csharp
builder.Services.AddBifrost(options => options
    .UseInMemory()
    .AddJob<ImportJob>()
    .AddTelemetry());
```

Connect Bifrost instrumentation to OpenTelemetry when configuring tracing and metrics:

```csharp
builder.Services.AddOpenTelemetry()
    .WithTracing(tracing => tracing.AddBifrostInstrumentation())
    .WithMetrics(metrics => metrics.AddBifrostMeters());
```

## Instruments

The `ActivitySource` is named `Bifrost` and emits:

- `bifrost.job`
- `bifrost.step`
- `bifrost.chunk`

The `Meter` is named `Bifrost` and includes:

- `bifrost.items.read`
- `bifrost.items.written`
- `bifrost.items.filtered`
- `bifrost.items.skipped`
- `bifrost.chunks.committed`
- `bifrost.step.duration`
- `bifrost.job.duration`

Export and retention are controlled by the OpenTelemetry providers and backends configured by the
application.
