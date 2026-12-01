# The branch fix/inbox-tests-read-no-environment is still on the remote after its change was merged

- **Found:** 2026-12-01
- **Who can move it:** the owner
- **Waits on:** nothing

`origin/fix/inbox-tests-read-no-environment` holds one commit, `c75a6da`. Its change reached `main` as `f4615f6` through pull request 101, which was squash-merged, so the branch holds nothing `main` lacks. `git cherry` does not mark it as applied only because the squash gave the commit a different patch id; the two diffs were compared by reading.

`AGENTS.md` says a branch ends merged or abandoned, never parked. The branch can be deleted. It was left in place here because deleting a remote branch is the owner's call.
