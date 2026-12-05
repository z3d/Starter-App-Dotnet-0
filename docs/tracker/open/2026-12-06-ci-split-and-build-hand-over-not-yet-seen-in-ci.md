# The CI test split, the build hand-over and the per-image jobs have not yet run in CI

- **Found:** 2026-12-06
- **Who can move it:** an agent, after a CI run of the template and one of a product on a self-hosted runner
- **Waits on:** a CI Build run on `main` of the template; a product's run on its self-hosted runner after it merges this

Made on branch `ci-split-and-waits` (`docs/decisions/2026-12-06-ci-splits-tests-by-trait-and-hands-the-build-over.md`). Checked on a Mac on 6 December 2026, not in CI:

- `StarterApp.Tests` lists 1,574 tests: 1,264 under the fast filter, 310 under the one shard; none of the fast set is a class on the shared fixtures. The fast set passed (1,269 run, the theories expanded, plus 22 in the AppHost project with the Aspire facts skipped) with `DOCKER_HOST` pointed at nothing.
- `TestSplitConventionTests` failed on each temporary break: a fixture class without the trait, the hook back on the name filter, a shard narrowed to one class, a second shard over one class, a probe class with `IClassFixture<TestDatabaseFixture>`, the shard on the csproj, and the test folder dropped from `build-output.sh`.
- `build-output.sh hand-over` (with `RUNNER_KIND=self-hosted` and a scratch root) handed over 117 MB; `take` in a second worktree of the same commit took it and rewrote the manifest; with `RUNNER_KIND=github-hosted` it said the job builds. In that worktree, with no `obj/`, the shard's DLL command ran 311 tests and all passed in 68 s; `dotnet test <csproj> --no-build` ran nothing and exited 0; `ContentRootTests` failed with the builder's manifest left in place; and `dotnet run --no-build` of the taken API started it (it stopped for want of a connection string, as expected outside a stack).
- With `IDP_WAIT_SECONDS=1`, `idp_start` printed the container's state and log and returned 1.

Not run here: the browser tests (the 360 s wait, `E2E_BUILT=1`, the phone-width tolerance against a real Chromium), the Aspire tests (the 12-minute deadline), the per-image jobs, and `actionlint` (not installed). What only CI shows:

- On a hosted runner (the template): every later job logs `this job builds` and passes; the shard runs the DLL its own build made; `runner.environment` is `github-hosted`, so the NuGet cache is used; the checks report as `integration (all)` and `docker-build (<image>)`.
- On a self-hosted runner (a product): the later jobs log `took the build of <sha>`, the shard and the browser steps pass without compiling, the folder is pruned to three, and the build job's time falls with the fixture classes out of its fast step.
