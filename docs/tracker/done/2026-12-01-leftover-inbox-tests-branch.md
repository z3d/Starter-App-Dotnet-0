# The branch fix/inbox-tests-read-no-environment is still on the remote after its change was merged

- **Found:** 2026-12-01
- **Who can move it:** the owner
- **Waits on:** nothing
- **Done:** 2026-12-02

`origin/fix/inbox-tests-read-no-environment` holds one commit, `c75a6da`. Its change reached `main` as `f4615f6` through pull request 101, which was squash-merged, so the branch holds nothing `main` lacks. `git cherry` does not mark it as applied only because the squash gave the commit a different patch id; the two diffs were compared by reading.

`AGENTS.md` says a branch ends merged or abandoned, never parked. The branch can be deleted. It was left in place here because deleting a remote branch is the owner's call.

## What was wrong

The branch was parked after its change had merged. By 2 December 2026 it was gone from the remote: `git ls-remote --heads origin` lists only `main`. Who deleted it was not checked.
