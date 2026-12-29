# Troubleshooting

## The job starts from the beginning after a process restart

Check that the host uses a relational repository rather than `UseInMemory()`. Confirm that the
restart uses the same job name and identifying parameters, and that the reader saves its progress in
the execution context.

## A launch creates a new job instance

The job name and identifying parameters determine the instance. Compare those values between
launches. A changed identifying value, such as a run ID, intentionally distinguishes a new instance.

## A step is skipped on restart

Completed steps are skipped when the same job instance is restarted. If the job definition or input
has changed, use a new identifying parameter set rather than expecting a completed step to execute
again.

## Schema initialization fails

Verify the connection string, database availability, and the database identity's permissions to
create the schema objects. Check provider-specific naming: SQL Server/PostgreSQL use schemas, while
MySQL/MariaDB use prefixed table names.

## Integration tests cannot start a database

Ensure a compatible container engine is running and accessible to Testcontainers. The repository's
integration fixtures can mark a provider unavailable when a container engine is not available; run
the integration suite in an environment configured with the required database containers.

## Execution context exceeds its size limit

Store only restart cursors or compact state in the execution context. Keep the full input or business
payload in an application data store. The default context limit is 64,000 bytes and provider limits
may differ.

## Find the relevant guide

- Persistence and schema: [Relational persistence](../guides/persistence.md)
- Job instance behavior: [Restartability](../concepts/restartability.md)
- Retry and skip policy: [Retry and skip](../guides/retry-and-skip.md)
- Test infrastructure: [Testing](../guides/testing.md)
