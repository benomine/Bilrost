# Agent guidance

- For repository-wide context and validation commands, read `.github/copilot-instructions.md`.
- For tasks that create, configure, troubleshoot, or review Bilrost jobs, follow
  `.github/skills/bilrost-usage/SKILL.md`.
- Treat `docs/content` as the user-facing guide. Verify API signatures against the current source and
  tests before generating code; do not infer signatures from old examples.
- Keep application integration work separate from Bilrost library changes. Do not edit library
  internals unless the requested task requires it.
- If asked only to explain or document behavior, do not change source code.
