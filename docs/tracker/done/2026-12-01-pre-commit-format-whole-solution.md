# The agents' commit hook spent over half a minute formatting the whole solution, and failed on a clean tree whose restore was old

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-01

Seen in a product made from this template, whose `.claude/hooks/pre-commit.sh` has the same format step: before every commit that changed code, `dotnet format --verify-no-changes` over the whole solution took 33 to 39 seconds on an M5 Mac (9 projects, 1,675 C# files), and far longer on a slower machine. On a checkout whose test projects had last been restored weeks before their lock files changed, the same step reported about 2,100 errors (`CS0246`, `IDE0005`, `IDE0060`) on an unchanged `main` until `dotnet restore` was run by hand.

## What was wrong

The format step checked every file with every rule. The style and analyzer rules need a compile of each project, which is where the time went (whitespace 5 seconds, style 20, analyzers 41, each run alone), and the build that follows in the same hook already fails on those rules (`EnforceCodeStyleInBuild`). Limiting the full check to the changed files did not help enough: one changed test file still took 24 seconds, because its whole project is compiled.

The hook restored only a project that had never been restored, so a restore older than `packages.lock.json` or `Directory.Packages.props` was used as it stood.

Now the format step is `dotnet format whitespace --folder` on the C# files the commit changes: no restore, no compile, about a second. A changed `.editorconfig`, or more than fifty changed files, checks every file (about 4 seconds). The hook restores when a project's restore is missing or older than its project file, its lock file or `Directory.Packages.props`. The build and the fast tests run as before, and `.githooks/pre-push` still runs `dotnet format` over the solution.

`HookScriptTests.PreCommit_ChecksTheWhitespaceOfTheCSharpFilesTheCommitChanges`, `PreCommit_ChecksEveryFileWhenTheRulesChangeOrTheFilesWouldNotFitACommandLine`, `PreCommit_BuildsAndTestsWhenNoCSharpFileChanged` and `PreCommit_RestoresWhenTheRestoreIsOlderThanWhatItWasMadeFrom` failed before it. Not measured on Windows.
