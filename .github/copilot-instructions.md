# Bilrost repository instructions

Bilrost is a Spring Batch-style batch processing framework for .NET. It targets `net10.0` and
`net11.0`; the repository pins its SDK in `global.json`. The main areas are:

- `src/Bilrost`: core contracts, builders, and execution engine.
- `src/Bilrost.Extensions.DependencyInjection`: host and worker registration.
- `src/Bilrost.Data` and `src/Bilrost.Data.*`: relational repository and database providers.
- `src/Bilrost.Aspire*`, `src/Bilrost.Telemetry`, and `src/Bilrost.*` file adapters: integrations.
- `samples`: worker and Aspire examples.
- `tests`: TUnit tests and integration coverage.
- `docs/content`: consumer-facing Bilrost documentation.

For Bilrost-focused assistance, use `.github/agents/bilrost-expert.agent.md` or the
`.github/skills/bilrost-usage/SKILL.md` workflow. IDE users can also invoke the task templates in
`.github/prompts`.

When helping someone use Bilrost, start with `docs/content/index.md` and its linked guides. For exact
signatures or behavior, confirm the current implementation and tests; the README or architecture
notes may lag behind code.

Prefer the existing model: `IJob` contains named steps; a chunk step connects a reader, optional
processor, and writer; `Batch.Step<TIn, TOut>(name)` builds steps with a repository. Use a relational
repository when execution metadata must survive process restarts. `UseInMemory()` is for examples and
tests, not durable production execution.

Design restartable jobs around stable job/step names, deliberate identifying parameters, and compact
reader checkpoints in the execution context. Do not promise exactly-once behavior for arbitrary
external side effects; consider destination idempotency and the actual transaction boundary. Retry
and skip policies should be finite and limited to appropriate exception types.

Tests use TUnit with Microsoft Testing Platform. Core tests:

```powershell
dotnet test tests/Bilrost.Core.Tests/Bilrost.Core.Tests.csproj -c Release
```

Integration tests:

```powershell
dotnet test tests/Bilrost.Integration.Tests/Bilrost.Integration.Tests.csproj -c Release
```

The integration suite may require an available container engine. Run the smallest relevant test
project first, and do not claim a check passed unless it was run.
