# Testing Bifrost jobs

`Bifrost.Testing` provides harnesses, fixtures, and assertions for testing batch jobs with TUnit.
Use an in-memory harness for fast tests of job behavior, SQLite file-backed tests where persisted
metadata matters, and a relational provider fixture for database-specific integration coverage.

## Run the repository tests

From the repository root:

```powershell
dotnet test tests\Bifrost.Core.Tests\Bifrost.Core.Tests.csproj -c Release
dotnet test tests\Bifrost.Integration.Tests\Bifrost.Integration.Tests.csproj -c Release
```

The core test project is intended to run without a database container. Integration tests include
provider-specific coverage and use Testcontainers fixtures for supported database engines. A
container runtime must be available for those fixtures to run.

## Test restart behavior

For restartable jobs, include a test that:

1. Launches a job with identifying parameters.
2. Causes or simulates a failure after at least one successful checkpoint.
3. Launches the same job again with the same identifying parameters.
4. Verifies that completed work is not repeated and remaining input is processed.

Also test the behavior for a new identifying parameter set. That should represent a distinct job
instance.

Fixtures may be shared across a TUnit test session and can be marked not to run in parallel when they
share mutable database state. Follow the fixture's documented lifetime and isolation requirements.
