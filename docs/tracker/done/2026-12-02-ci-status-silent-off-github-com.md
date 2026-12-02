# The session-start CI check says nothing when the repository is not on github.com

- **Found:** 2026-12-02
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-02

With an `origin` on any host other than `github.com`, `.claude/hooks/ci-status.sh` exits at once at session start and says nothing, whatever the state of CI on `main`.

## What was wrong

The script took the repository from the `origin` address only when the address contained `github.com`, so on any other host it found no repository and stopped before asking `gh` anything. It now reads the host and the repository from any `https`, `ssh` or `git@host:` address and passes both to `gh` (`-R host/owner/repo`); a remote that is a local path is still ignored. `HookScriptTests.CiStatus_AsksTheHostTheRemoteNames` failed before the fix.
