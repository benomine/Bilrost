# Your first job

A Bifrost job is an `IJob` with a name and an ordered collection of steps. A chunk-oriented step
connects an item reader, an optional processor, and an item writer.

The following example shows the shape of an import step. The reader, processor, and writer are
application-specific implementations; Bifrost also provides adapters for common file formats.

```csharp
using Bifrost;

public sealed class ImportJob : IJob
{
    public string Name => "import-orders";

    public IStep[] Steps =>
    [
        Batch.Step<Order, Order>("import-orders")
            .Chunk(500)
            .Reader(new FixedWidthItemReader<Order>(stream, columns, MapOrder))
            .Processor(new DedupProcessor())
            .Writer(new DbBatchItemWriter<Order>(connection, "insert order", Bind))
            .Retry<IOException>(maxAttempts: 3)
            .Skip<FormatException>(limit: 10)
            .Build(repository)
    ];
}
```

The example's `stream`, `columns`, mapping function, database connection, and repository are placeholders
for dependencies supplied by your application. Build the step with the repository used by the job.

## Register and launch

Register the job with the host's Bifrost builder:

```csharp
builder.Services.AddBifrost(options => options
    .UsePostgres(builder.Configuration.GetConnectionString("batch"), schemaName: "bifrost")
    .EnsureSchemaOnStartup()
    .AddJob<ImportJob>()
    .AddJobWorker<ImportJob>(parameters: "run.id=1 file=orders.csv"));
```

`AddJobWorker` configures a hosted worker for the selected job and its parameters. If the application
launches jobs through another mechanism, register the job without adding a worker. For a database-free
host, choose `UseInMemory()` instead of a relational provider.

## What happens during execution

1. Bifrost identifies or creates the job instance using the job name and identifying parameters.
2. The job runner starts its steps in order, unless a configured flow changes the path.
3. Each chunk reads items, processes them, and passes the resulting items to the writer.
4. Step and job execution metadata is updated by the configured repository.

Continue with [jobs and steps](../concepts/jobs-and-steps.md), [chunk processing](../concepts/chunk-processing.md),
and [restartability](../concepts/restartability.md).
