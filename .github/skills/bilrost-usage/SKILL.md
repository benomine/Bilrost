---
name: bifrost-usage
description: Help create, configure, troubleshoot, and test .NET applications using Bifrost batch jobs, chunk steps, persistence, and integrations.
---

# Bifrost usage

Use this skill when a task involves using Bifrost in an application: defining jobs or steps, launching
work, choosing persistence, handling restartability, configuring providers, or testing a Bifrost job.
For changes to Bifrost's own internals, use the repository's source and tests as the primary guide.

## Start with the repository

- Consumer guides: `docs/content/index.md`.
- API and package map: `references/api-map.md`.
- Job design/review checks: `references/job-design-checklist.md`.
- Relevant implementation: `src/Bifrost/Builders.cs`, contracts under `src/Bifrost/Core`, and the
  specific provider/integration project.
- Relevant tests: `tests/Bifrost.Core.Tests` and `tests/Bifrost.Integration.Tests`.

The implementation and tests are authoritative for current signatures. If they disagree with a
documentation example, verify the current API and mention the discrepancy rather than silently
generating code for an unverified signature.

## Workflow

1. **Clarify the workload.** Identify input and output types, source and destination, launch model,
   expected volume, persistence needs, and how a new logical run is identified.
2. **Choose metadata storage.** Use a relational provider for durable/restartable production jobs.
   Use `UseInMemory()` for tests, demos, or intentionally process-local execution.
3. **Compose the job.** Use `IJob` and named steps. Prefer chunk processing with a reader, processor
   when transformation/filtering is needed, and writer. Verify the current builder signature before
   writing the final code.
4. **Design restart behavior.** Keep job and step names stable, distinguish logical inputs through
   identifying parameters, and persist only the small cursor/watermark needed to resume.
5. **Bound failure handling.** Retry only transient, appropriate exceptions; skip only records that
   are safe to omit and keep limits finite. Consider idempotency for external writes.
6. **Integrate the host.** Use the existing DI, worker, Aspire, telemetry, and provider helpers when
   they match the application. Do not add a dependency or integration package without need.
7. **Test the behavior.** Cover mapping and processing, failure/retry/skip behavior when relevant,
   and restart from a successful checkpoint. Use provider integration tests only for behavior that
   depends on that provider.

## Guardrails

- Do not assume metadata persistence and application writes form one atomic transaction.
- Do not describe arbitrary external effects as exactly-once.
- Do not put input datasets or large business payloads in the execution context.
- Do not invent constructors or fluent methods. Confirm them in source/tests.
- Keep user-facing examples consistent with the currently supported target frameworks and package
  names.
- When a requested task is documentation-only, do not change source code.
