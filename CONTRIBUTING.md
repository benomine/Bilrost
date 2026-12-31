# Contributing to Bilrost

Bilrost is a Spring Batch–style batch framework for .NET, targeting `net10.0` and `net11.0`.
This guide covers the conventions the project follows so that reviews stay fast and the
performance contract is not accidentally broken.

## Prerequisites

- The .NET SDK pinned by `global.json` (SDK `11.0.101`). `dotnet build` picks it up automatically.
- A container engine (Podman or Docker) for the integration suite. On Windows, `podman machine start`
  exposes `\\.\pipe\docker_engine`; no `DOCKER_HOST` is required. Integration tests skip themselves
  when no engine is reachable, so they are never required for a green unit run.
- Node.js for the documentation site (`docs/`, Docusaurus).

## Layout

```
src/Bilrost                                  core contracts, builders, execution engine
src/Bilrost.Extensions.DependencyInjection   host, worker, health-check registration
src/Bilrost.Data, src/Bilrost.Data.*         relational repository + MSSQL/Postgres/SQLite/MySQL-MariaDB
src/Bilrost.Csv, .FixedWidth, .Excel         item readers and writers
src/Bilrost.Telemetry, .Aspire, .Aspire.Hosting, .Dashboard
src/Bilrost.Testing                          container fixtures shared with consumers
tests/                                       TUnit test projects (MTP)
docs/content                                 user-facing documentation
```

## Building and testing

```powershell
dotnet build Bilrost.slnx -c Release                                   # net10.0 + net11.0
dotnet test tests/Bilrost.Core.Tests/Bilrost.Core.Tests.csproj -c Release
dotnet test tests/Bilrost.Integration.Tests/Bilrost.Integration.Tests.csproj -c Release
```

Test projects are Microsoft Testing Platform console apps (`IsTestingPlatformApplication=true`)
written with TUnit. Run the smallest relevant project first. Do not claim a check passed unless you
ran it.

Coverage is collected with the testing platform flags, and the CI merges the unit and integration
reports:

```powershell
dotnet test tests/Bilrost.Core.Tests/Bilrost.Core.Tests.csproj -c Release `
  --coverage --coverage-output coverage-core.xml --coverage-output-format cobertura `
  --results-directory artifacts/coverage
```

Set `BILROST_TEST_POSTGRES`, `BILROST_TEST_MSSQL`, `BILROST_TEST_MYSQL` or `BILROST_TEST_MARIADB` to
an already-running server to reuse it; the fixture prepares the isolated `bilrost_test` schema.

### Mutation testing

Mutato is pinned as a local tool. Only unit test projects are mutated; Aspire projects and the
integration suite are excluded by `.mutato/config.json` because container fixtures are not
deterministic mutation targets.

```powershell
dotnet tool restore
dotnet tool run mutato doctor
dotnet tool run mutato
```

### Conventions for tests

- One file per theme, class marked `[NotInParallel]` when it shares state, static counters in
  `ConcurrentQueue`/`ConcurrentDictionary`.
- Assert against values you measured, not guesses. When an expectation fails, read the reported
  actual value and correct the expectation.
- TUnit assertions are awaited: `await Assert.That(x).IsEqualTo(y)`, `.IsEquivalentTo(collection)`,
  `.IsTrue`, `.IsNull`, `.IsGreaterThan(n)`. Assign to a local before asserting.
- `ref struct` row types (`CsvRow`, `CsvWriterRow`) can only be used inside synchronous row
  lambdas; never store them in fields.
- Cover disposal explicitly (sync `Dispose`, `await using`, double-dispose guard).

## Performance contract

The engine is throughput-bound, so these rules are binding:

- Allocation-free hot paths: `Span`/`Memory` iteration, pooled buffers, `ArrayPool` for buffers,
  `ValueTask` for async, `ReadOnlyMemory<T>` for chunks.
- No `string.Split`, no regular expressions, no reflection in the hot path. AOT-friendly
  source-generated JSON only.
- Cached SQL per dialect (prepared statements keyed by slot, reused per connection), ordinal
  comparisons, no culture-dependent formatting on the execution path.
- Disposal guards as a single boolean check; `SqliteConnection.ClearAllPools()` before deleting a
  database file.

Releases use `ServerGarbageCollection`, `ConcurrentGarbageCollection` and `TieredPGO`; keep them.

## Async and API contract

- Every async member returns `ValueTask` (or `IAsyncEnumerable` for streaming readers).
- Step execution ids are negative before persistence; job key is the SHA-256 signature of
  identifying parameters. Keep the canonical `BATCH_*` schema mapping.
- Public API changes must keep XML documentation (`GenerateDocumentationFile` is on) and be
  described in the PR: name, signature, semantics, and the migration path for callers.

## Documentation

`docs/content` is the user-facing guide, published on GitHub Pages. Verify API signatures against
the current source **and** tests before writing examples — the README and architecture notes can lag
behind the code. Update the matching page in the same pull request as the API change.

## Pull requests

- Use `.github/pull_request_template.md`.
- One concern per pull request; keep library changes separate from application-integration examples.
- Conventional commit prefixes (`feat`, `fix`, `test`, `docs`, `perf`, `refactor`, `build`, `chore`)
  with a scope, e.g. `perf(core): span de balayage des lignes CSV`.
- Include the test evidence you ran (unit count, integration result, coverage delta, mutation score
  when relevant).
- `git push` must be green on `build.yml` (build + pack), `test.yml` (unit, then integration against
  live MSSQL/PostgreSQL service containers), and `mutation.yml` (PR score + weekly full run).

## Reporting issues

Open an issue for bugs, provider-specific schema behaviour, and performance regressions. Include the
job/step names, the parameters, the provider, and the exact failing test output. For anything
involving credentials or a live server, redact the connection string.

Bilrost is released under the [MIT license](LICENSE.md). Contributions are submitted under the same
terms.
