# Chunk processing

Chunk processing bounds the amount of data held in memory and groups writes into manageable units.
For each chunk, Bilrost reads items, optionally processes them, and supplies the output items to the
writer. The configured chunk size is the number of items handled before the chunk is committed and
execution metadata is checkpointed.

```csharp
Batch.Step<Order, NormalizedOrder>("normalize-orders")
    .Chunk(500)
    .Reader(orderReader)
    .Processor(normalizer)
    .Writer(orderWriter)
    .Build(repository);
```

## The three stages

- **Reader** obtains the next input item. A reader can also be backed by an asynchronous enumerable.
- **Processor** transforms an input into an output. It can filter an item rather than emitting an
  output.
- **Writer** handles the output items for a chunk.

The generic input and output types can differ. This is useful when parsing, validating, or normalizing
records before they reach the destination.

## Choosing a chunk size

A larger chunk can reduce per-chunk overhead, but typically uses more memory and makes each unit of
work larger. A smaller chunk checkpoints more frequently but can increase overhead. Select a size
based on item size, destination capacity, and recovery requirements, then measure it with representative
data.

The default chunk size is 100; configure a different value in the step or through Bilrost's host
options.

## Failure and checkpoint boundaries

Retry and skip policies apply to configured exception types. A successful chunk is the practical
recovery boundary: on a later restart, the reader uses the saved execution context to resume from its
checkpoint. Ensure that reader state needed to resume is stored in the execution context and that
writer effects are safe for the retry and restart behavior of your application.

The exact transaction boundary depends on the configured writer and persistence setup. Do not assume
that a write to an application database and a metadata update in a separate repository are one
distributed transaction.
