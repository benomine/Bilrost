# Restartability

Relational persistence lets Bifrost retain job and step metadata between processes. When the same job
is launched with the same identifying `JobParameters`, Bifrost reuses the corresponding job instance.
Each launch is an execution of that instance.

On restart:

- Steps that completed successfully are skipped.
- Incomplete work resumes from the execution context checkpoint saved by the reader/step.
- The repository retains execution status and statistics for inspection.

This behavior is only useful when the application gives the reader enough state to resume correctly.
For example, a file reader may persist its line position; a database reader may persist a keyset
watermark. Persist the smallest stable cursor needed to continue.

## Designing restartable jobs

1. Use stable job and step names. Changing them can change how previously stored metadata maps to the
   job definition.
2. Decide which parameters identify a logical input. Identifying parameters determine instance reuse;
   non-identifying values can describe execution details without defining a new instance.
3. Persist reader progress in the execution context at a point consistent with successful chunk
   processing.
4. Make external writes idempotent or otherwise safe if work can be retried after a failure.
5. Test a failure between chunks and verify that a second launch neither loses nor duplicates data.

Restartability does not make arbitrary external side effects exactly-once. Coordinate transactions,
idempotency keys, or compensating behavior with the destination system.
