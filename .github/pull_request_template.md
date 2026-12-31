## Description

<!-- What does this pull request change, and why? One concern per pull request. -->

## Related issues

<!-- `Fixes #123`, `Refs #456`. Omit if none. -->

## Type of change

- [ ] New feature (`feat`)
- [ ] Bug fix (`fix`)
- [ ] Performance improvement (`perf`)
- [ ] Refactor (`refactor`)
- [ ] Tests only (`test`)
- [ ] Documentation (`docs`)
- [ ] Build / CI (`build`, `ci`)
- [ ] Breaking change (public API, schema, or persisted state)

## How to test

```powershell
dotnet build Bilrost.slnx -c Release
dotnet test tests/Bilrost.Core.Tests/Bilrost.Core.Tests.csproj -c Release
# when provider behaviour is involved:
dotnet test tests/Bilrost.Integration.Tests/Bilrost.Integration.Tests.csproj -c Release
```

## Evidence

<!-- Paste the output you actually observed. Do not claim a check passed without running it. -->

- Unit tests: `total: __ , failed: __`
- Integration tests: `total: __ , failed: __ , skipped: __`
- Coverage delta (unit + integration merged): `__ % -> __ %`
- Mutation score (if the change touches mutated code): `__ %`

## Checklist

- [ ] Tests added or updated for the change; expectations match measured output, not guesses
- [ ] Hot path stays allocation-free (`Span`/`Memory`, `ArrayPool`, `ValueTask`, no `string.Split`, no regex, no reflection)
- [ ] SQL stays cached per dialect, comparisons stay ordinal
- [ ] Public API changes are documented in XML comments and in `docs/content`
- [ ] Disposal paths covered (sync `Dispose`, `await using`, double-dispose guard)
- [ ] Integration suite and Aspire projects excluded from mutation targets
- [ ] Connection strings and credentials redacted in any pasted output
- [ ] No sample, generated, or build-artifact files committed

## Provider notes

<!-- Which providers are affected (MSSQL, PostgreSQL, SQLite, MySQL/MariaDB)? Any schema,
timestamp, sequence, or dialect behaviour involved? Delete this section if not applicable. -->

## Persistence and restart impact

<!-- Does this change what is written to the `BATCH_*` tables, the job key signature, step
context contents, or restart/stop semantics? Delete if not applicable. -->
