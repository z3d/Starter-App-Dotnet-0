# A mutation run over many modules did not finish in one runner's hour

- **Found:** 2026-12-28
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-28

Found in a derived product with fifteen modules: the shared kernel took 17 minutes, and the modules had not finished after 43 more.

## What was wrong

The workflow ran everything on one runner, with a limit of 60 minutes. Each part has a runner of its own now: here the shared kernel and the sample domain, and in a derived product its modules in as many parts as they need. Every part is scored by the tests of every module (`TESTS_OF`), so a score means the same in one run or in parts.

`MutationScopeConventionTests` holds the workflow's parts to every name in the script, each once, and `TESTS_OF` to every module named; both failed before the change, as did the script's test of a run over one module. The workflow itself can be seen only on GitHub.
