# CI splits the tests by trait, runs the integration tests in shards from a handed-over build, and builds each image in its own job

- **Date:** 2026-12-06
- **Decided by:** the owner (the port), with the choices below delegated to the agent that made it
- **Status:** Accepted

Ported from a product built from this template, where its CI on a slow self-hosted runner failed three ways: the build job ran out of time because its fast step also ran tests on the shared database, the browser job gave up because Keycloak took longer than 120 s to start, and one docker-build job building every image ran out of time. That product fixed each and showed the fix in a CI run.

**Which tests are fast.** A class on the shared database and web host carries `[Trait("Category", "Integration")]` and the fast filter is `Category!=Integration`, checked by `TestSplitConventionTests` against what xUnit discovers. The alternative was to keep the name match (`FullyQualifiedName!~Integration`) and move every such class into an `Integration` namespace: a class in the wrong namespace then runs in the fast step with nothing to say so, which is how the nine command-handler classes here got there.

**One shard.** The template's integration step took 90 s on a hosted runner (run 47525573212), so it keeps one shard, `all`, as a matrix a product can extend (`docs/runbooks/ci-test-split.md`). The alternative, the source's twelve, was sized for a test count many times this one.

**The build is handed over on a self-hosted runner and rebuilt on a hosted one.** On a self-hosted runner the build job leaves its Release output in a folder on the machine and later jobs of the same run take it; on a GitHub-hosted runner, where each job is a fresh machine, each job builds for itself. The alternative was an Actions artifact uploaded by the build job and downloaded by each later job, which works on both. The source chose against it, and this keeps its choice: every push would upload and download the build against the plan's artifact quota, while on the self-hosted machine a local copy takes seconds, and on a hosted runner a build takes about as long as the download would.

**Keycloak waits 360 s in CI** and says why when it gives up; the local default stays 120 s. **One image per `docker-build` job**, so each fits its 20 minutes and one failing leaves the others' results. **The Aspire fixture's boot has a 12-minute deadline** and names every resource's state when it passes.

**Touch targets allow 1/128 px.** `phone-width.spec.ts` compares heights with `44 - 1/128`. Blink sizes boxes in 1/64 px layout units, so a box that layout makes shorter than 44 measures at most 43.984375 and still fails, while a 44-pixel box read back as 43.9998779296875 passes. The alternative, rounding the height, would pass a box half a pixel short.

**Re-add trigger:** the template's integration step takes more than half of its job's 25 minutes on a hosted runner (then size shards); a product's later jobs on a self-hosted runner log `this job builds` on most runs while the build job handed over (then the hand-over is not reaching them, and an artifact is worth its quota); or Keycloak misses its 360 s wait with its log showing it still starting.
