Help me create a Bilrost job for the workload I describe.

First identify the input format and type, transformation/filtering rules, destination, launch method,
database provider, volume/chunk requirements, identifying job parameters, and restart/failure
expectations. Ask for information that is essential but missing; otherwise state reasonable
assumptions.

Use the repository's Bilrost usage skill and current public APIs. Verify builder, reader, writer, and
registration signatures in source/tests before generating code. Prefer a small `IJob` with named
chunk steps. Include focused TUnit coverage for the important behavior and restart semantics. Do not
claim exactly-once writes or cross-store atomicity unless the implementation proves it.
