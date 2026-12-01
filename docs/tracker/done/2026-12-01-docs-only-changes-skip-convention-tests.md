# A change to documentation alone runs no CI and no local gate, but several convention tests read only documentation

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-01

Seen in `.github/workflows/ci.yml` lines 4 to 21 and `.githooks/doc-only`. A push or pull request whose every path is under `docs/` or ends in `.md` starts no CI run, and the pre-commit and pre-push hooks skip on the same rule.

`RecordFolderConventionTests` reads `docs/decisions/` and `docs/tracker/`. `AgentInstructionConventionTests` reads `AGENTS.md`, `CLAUDE.md` and `.claude/rules/*.md`, including the size limit on `AGENTS.md`. `KnowledgeBaseConventionTests` reads documentation too. A tracker entry with a wrong header, a badly named decision file or an oversized `AGENTS.md` can therefore reach `main` unchecked, and the next code change by someone else goes red for a reason that is not theirs.

Confirmed by reading the workflow, the hook and the tests. This entry's own pull request is such a change, so its convention tests were run by hand.

A likely fix: stop excluding `AGENTS.md`, `CLAUDE.md`, `.claude/**`, `docs/decisions/**` and `docs/tracker/**` in both places, or add a small job that always runs only those convention tests.

## What was wrong

The rule that a change to `docs/` or `*.md` needs no build was applied as "run nothing", in CI's path filter and in both hooks, while two test classes read exactly those files: `RecordFolderConventionTests` and `AgentInstructionConventionTests`. `KnowledgeBaseConventionTests`, named above, reads only the JSON under `docs/`, which was never treated as documentation, so it is not part of this.

`.githooks/doc-checks` now names those two classes once and runs them. `.githooks/pre-push` and the pre-commit hook call it when every changed path is documentation, where they used to exit, and the full gate is still skipped for such a change. `ci.yml` keeps its path filter and is unchanged. A second workflow, `docs.yml`, starts for a change that touches `docs/` or a `.md` file and calls `.githooks/doc-checks`. A change that touches both code and documentation starts both workflows, so those two test classes run twice for it; that is a few minutes and was accepted to leave `ci.yml` alone. (A first version removed the filter from `ci.yml` and decided inside the run; the owner preferred `ci.yml` as it was.) A documentation-only push now needs a clean, checked-out tree, as a code push already did, because the tests read the working tree.

Run: the hook tests, which failed on the old hooks for the four new cases (a documentation-only push and commit each run only those tests, and each is refused when one fails), and by hand in a worktree, a tracker entry with a bad header blocked a documentation-only push and a sound one passed. Not run: `docs.yml` itself, which cannot run on this machine; its YAML parses, nothing more.
