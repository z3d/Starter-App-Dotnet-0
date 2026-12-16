---
name: testing-strategy
description: Choosing the right test project, FsCheck property tests, and writing convention tests that catch their regression. Also how to judge whether a test is worth having and can fail. Use when writing or modifying tests, adding a structural rule, reviewing or strengthening existing tests, or deciding whether a generated test should be merged.
user-invocable: false
---

# Testing Strategy

## The rules

- **Convention tests assert presence *and* behaviour.** Proving a type injects a dependency doesn't prove any code calls it. Use the IL-scan helpers in `ConventionTestBase`; **never hand-roll a raw IL byte loop** — an operand byte read as an opcode silently produces a passing test. → [reference/convention-authoring.md](reference/convention-authoring.md)
- **Never let a discovered set go empty.** Any test filtering types must `Assert.NotEmpty` first, or a renamed suffix turns it into a vacuous pass.
- **Prove a new convention fails before trusting it.** Inject the exact regression, confirm the intended failure message, revert, confirm green. After reverting by file copy, `touch` the source — a stale mtime makes MSBuild skip the rebuild and a stale-DLL failure looks real.
- **The tests are on xUnit v3, run by `dotnet test` under VSTest.** A test project sets `<IsTestingPlatformApplication>false</IsTestingPlatformApplication>`; without it the .NET 10 SDK refuses `dotnet test`, and moving to Microsoft Testing Platform instead breaks every `--filter`. Stryker runs the same executable with `--test-runner mtp`. `IAsyncLifetime` members return `ValueTask`, `ITestOutputHelper` is in `Xunit`, and a `FactAttribute` subclass passes the caller's file and line to its base. → `docs/runbooks/xunit-v3.md`
- **Properties are for invariants, not examples.** FsCheck 3.x (`[Property]`, note the 3.x API differs from 2.x) is for laws that hold across all inputs — arithmetic on `Money`, round-trips on stock updates, "valid transitions never throw, invalid ones always do."
- **Consistency reports are advisory.** They land in `docs/_local/consistency-*.txt` per test run; deterministic rules belong in convention tests, and builds never gate on a distance.
- **A test must be able to fail, and be worth what it costs.** Show a new or strengthened test red once (break what it guards, restore). The test for a defect fix or a new business rule is written from the rule by a second agent that has not seen the fix. No silent skips, no loop over a set that can be empty, no name the body doesn't keep. Assert behaviour a person would notice, not that a setter sets. → [reference/test-worth.md](reference/test-worth.md)
- **Strengthen, don't delete.** `Consistency/`, convention tests and tests that pin a decision stay; a weak one gets a wider matcher or a real assertion.
- **A quiet rerun is what lets a failure be called load.** First check nothing else heavy is running (`ps -Ao pid,pcpu,command -r | head`, `podman ps`), then run the one test (`dotnet test --filter "FullyQualifiedName~<Name>"`, `npx playwright test <spec>`), not the suite. Failing again means a defect in the code or the test, whatever the first run looked like: a browser spec two sessions put down to load failed again on a quiet machine, and the cause was a cache the worker's writes never cleared.

## Where a test lives

Two test projects, split by cost:

- **`StarterApp.Tests`** — unit, convention, fuzzing, and API integration. `WebApplicationFactory<IApiMarker>` + Testcontainers PostgreSQL + Respawn per-test reset, run with `session_replication_role = replica` so a trigger that makes a table append-only does not refuse it. The fixture migrates as a login that is not a superuser, as a managed server's administrator is (`data-access`); the superuser's `ConnectionString` is for set-up, checks across tenants and the reset. In-process: fast, debuggable, Service Bus is a no-op. A class on that shared fixture (`[Collection("Integration Tests")]`) also carries `[Trait("Category", "Integration")]`, whatever its namespace: the fast step and the pre-commit hook run `Category!=Integration`, and CI runs the rest in the `integration` shards in `ci.yml`, a new class landing in the last shard unless another names it (`TestSplitConventionTests` checks both). A shard runs the test DLL the build job handed over (`.github/actions/build-output`), never the project: `dotnet test <csproj> --no-build` in a checkout with no `obj/` runs no test and passes. Such a test reads the repository through `TestPaths.RepoRoot`, found from the DLL's own folder, never a path baked in at build time (`ContentRootTests`).
- **`StarterApp.AppHost.Tests`** — full distributed app via `DistributedApplicationTestingBuilder`. Only for cross-service paths (API → outbox → Service Bus → Functions). Use `[AspireFact]` (skipped unless `STARTERAPP_ASPIRE_TESTS=true`); clients via `app.CreateHttpClient("api")`.

Read `Conventions/` before adding a rule and `Fuzzing/` before adding a property — both establish the local idiom.

## Depth

| Topic | Reference |
|---|---|
| Convention authoring: Best.Conventional built-ins, custom specs, the IL walker, verification discipline | [reference/convention-authoring.md](reference/convention-authoring.md) |
| Whether a test is worth having: the five questions, how tests here have passed on nothing, the deployed shape, what is left alone | [reference/test-worth.md](reference/test-worth.md) |

## Related skills

- `architecture-review` — the audit workflow these tests support
- `cqrs-patterns` — the handler rules most conventions encode
- `skill-authoring` — how a finding from a review or audit becomes a test, a rule or a skill
