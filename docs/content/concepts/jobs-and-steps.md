# Jobs and steps

## Jobs

A job is the top-level unit of work. It has a stable name and an ordered set of steps. Jobs may be
registered with dependency injection and launched by a hosted worker or through Bilrost's job
launcher/operator abstractions.

Use the same job name when you want executions with the same identifying parameters to belong to the
same job instance. Choose a new identifying parameter when the input represents a new logical run.

## Steps

A step is a named unit of work that Bilrost tracks independently. The main processing step type is
chunk-oriented: it reads and writes items in bounded batches. Job and step execution metadata includes
status and execution statistics, so operators can inspect progress and failures.

Build a chunk-oriented step with `Batch.Step<TIn, TOut>(name)`, then configure its chunk size, reader,
processor, writer, and optional policies or listeners. The step builder is completed with the
repository that stores execution metadata.

## Flows

For work that is not a simple linear sequence, `Batch.Flow(id)` creates a flow builder. The flow API
supports:

- `Next` to append a step.
- `Split` to run branches concurrently, with an optional maximum size.
- `Decision` to select a step based on an `IDecider`.
- `Switch` to choose a step based on a committed step count.
- `While` to repeat steps while a job-execution predicate is true.

Use flows only where the branching, parallelism, or repetition is part of the job's intended
semantics. A plain sequence of steps is easier to operate and troubleshoot.

## Listeners

Listeners provide lifecycle hooks around job, step, chunk, read, process, write, retry, and skip
events. Use them for cross-cutting behavior such as audit information or execution-specific
observation. Keep business transformations in the processor or writer rather than hiding them in a
listener.

See the [architecture reference](../reference/architecture.md) for the major runtime contracts.
