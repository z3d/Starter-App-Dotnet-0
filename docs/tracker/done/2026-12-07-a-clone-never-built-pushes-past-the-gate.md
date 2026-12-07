# A clone that was never built pushes to main without the pre-push gate

- **Found:** 2026-12-07
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-07

Git runs the hooks in `.githooks/` only when the clone's own `core.hooksPath` points there, and only `dotnet build` sets it (`Directory.Build.props`). A clone that is merged and pushed with git alone, never built, runs no `pre-push`: the push leaves with no format check, build or test. Seen on 7 December 2026, when a script cloned several repositories made from this template, merged their dependency updates and pushed each to main in under a minute; worktrees of built checkouts were gated, the fresh clones were not. `AGENTS.md` and `CONTRIBUTING.md` said a fresh clone needs no setup.

## What was wrong

Nothing checked that the gate would run. `.claude/hooks/pre-commit.sh` now refuses an agent's `git commit` or `git push` in a tree that has `.githooks/pre-push` but no `core.hooksPath` of `.githooks`, following `cd` and `git -C` to that tree, and says the one command that fixes it. `HookScriptTests` covers a push and a commit refused, a push into another such clone refused, and a push let through once the setting is there. `AGENTS.md` and `CONTRIBUTING.md` now say to set it before the first push. A person pushing from a clone they never built is still not stopped: git gives a repository no way to install its own hooks.
