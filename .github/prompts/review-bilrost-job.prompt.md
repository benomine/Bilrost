Review the selected Bifrost job and related tests for correctness and operational safety.

Use the Bifrost usage skill and verify current API behavior in source/tests. Check job/step identity,
parameter identification, persistence choice, chunk boundaries, reader checkpoint state,
reader/processor/writer responsibilities, retry/skip limits, duplicate side effects on retry or
restart, and focused TUnit coverage.

Report actionable findings first, with file and line references. Distinguish confirmed defects from
questions that depend on workload requirements. Do not modify files unless I explicitly ask for
fixes.
