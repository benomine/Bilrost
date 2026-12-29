# Retry and skip

Chunk steps can declare exception-specific retry and skip behavior:

```csharp
Batch.Step<Order, Order>("import-orders")
    .Chunk(500)
    .Reader(reader)
    .Processor(processor)
    .Writer(writer)
    .Retry<IOException>(maxAttempts: 3)
    .Skip<FormatException>(limit: 10)
    .Build(repository);
```

`Retry<TException>` applies a retry policy to the selected exception type. `maxAttempts` is the
configured maximum number of attempts. `Skip<TException>` permits the selected exception type to be
skipped up to the configured limit; once the limit is exceeded, the step cannot continue under that
policy.

Use retries for failures that may resolve on another attempt, such as a transient I/O failure. Use
skips only for records that are safe to omit and for which the application has an appropriate
diagnostic or audit trail. Do not retry permanent validation errors indefinitely or skip failures
that would silently corrupt downstream results.

Retry and skip listeners can observe these events. Keep listener work short and avoid introducing a
second failure path that obscures the original processing exception.
