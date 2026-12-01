# A large push printed "printf: write error: Broken pipe" from the pre-push hook

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-01

On a push whose changed-path list is bigger than a pipe buffer, `.githooks/pre-push` printed a write error. It was harmless (the gate still ran) but read as a failure. Seen only when the process running the hook ignores SIGPIPE; under a default SIGPIPE the writer dies silently.

## What was wrong

`pre-push` pipes the changed paths into `.githooks/doc-only`, which exited at the first path that is not documentation and left `printf` writing to a closed pipe. `doc-only` now reads the rest of its input before it exits. `HookScriptTests.PrePush_ReadsALargePushsPathsWithoutCuttingOffItsWriter` (2,000 paths, SIGPIPE ignored) failed on the write error before the fix. Fixed in commit dd9ef58.
