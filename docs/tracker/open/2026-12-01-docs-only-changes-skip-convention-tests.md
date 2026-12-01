# A change to documentation alone runs no CI and no local gate, but several convention tests read only documentation

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing

Seen in `.github/workflows/ci.yml` lines 4 to 21 and `.githooks/doc-only`. A push or pull request whose every path is under `docs/` or ends in `.md` starts no CI run, and the pre-commit and pre-push hooks skip on the same rule.

`RecordFolderConventionTests` reads `docs/decisions/` and `docs/tracker/`. `AgentInstructionConventionTests` reads `AGENTS.md`, `CLAUDE.md` and `.claude/rules/*.md`, including the size limit on `AGENTS.md`. `KnowledgeBaseConventionTests` reads documentation too. A tracker entry with a wrong header, a badly named decision file or an oversized `AGENTS.md` can therefore reach `main` unchecked, and the next code change by someone else goes red for a reason that is not theirs.

Confirmed by reading the workflow, the hook and the tests. This entry's own pull request is such a change, so its convention tests were run by hand.

A likely fix: stop excluding `AGENTS.md`, `CLAUDE.md`, `.claude/**`, `docs/decisions/**` and `docs/tracker/**` in both places, or add a small job that always runs only those convention tests.
