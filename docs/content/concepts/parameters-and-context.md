# Job parameters and execution context

## Job parameters

Job parameters describe a launch. Bifrost uses the identifying parameters together with the job name
to find or create the job instance. The same identifying values therefore mean “another execution of
this logical job,” not necessarily “a new job instance.”

For example, a launch can include values such as `run.id=1` and `file=orders.csv`. Choose identifying
values that distinguish different input sets or business runs. A run-id incrementer can generate a
new identifying value when a new instance is required.

## Execution context

The execution context is key/value state associated with a job or step and saved by the repository.
It is intended for restart data such as a file offset, current line, or database keyset watermark—not
for storing the entire input dataset.

Relational contexts are serialized with a source-generated `System.Text.Json` serializer. The default
maximum context size is 64,000 bytes; keep context small and stable, and check provider-specific
limits before raising the configured maximum.

Treat persisted context as durable application data: keep keys and value formats compatible across
deployments that may restart an execution created by an earlier version.
