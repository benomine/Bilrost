# Bifrost job design and review checklist

Use these questions when creating or reviewing a job. Report only relevant findings.

## Definition

- Are job and step names stable and descriptive?
- Does each step have a clear reader, optional processor, and writer responsibility?
- Is a linear sequence sufficient, or is a flow/branch/split actually required?
- Is the chunk size a deliberate choice based on item size, destination, and recovery needs?

## Launch identity and persistence

- Which parameters define a distinct logical job instance?
- Will the selected repository survive a process restart?
- Is the schema/connection configuration specific and documented for the chosen provider?
- Is the execution context limited to compact restart state?

## Recovery and failure behavior

- Can the reader resume from a durable cursor or watermark?
- Are completed steps expected to be skipped on restart?
- Are retries limited to transient failures and bounded?
- Are skipped records safe to omit and observable?
- Could retry or restart repeat an external write? Is idempotency required?
- Are transaction boundaries being stated only when confirmed by the implementation?

## Tests

- Is there a focused test for transformation or filtering behavior?
- Are retry/skip limits tested if they affect the job's contract?
- Does a restart test prove behavior after a successful checkpoint?
- Are provider-specific guarantees covered by integration tests when needed?
- Were the commands actually run, and are container prerequisites reported?
