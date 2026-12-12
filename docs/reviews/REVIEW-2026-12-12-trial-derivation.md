# Trial derivation by hand, 2026-12-11 to 2026-12-12

Scope: the outside reviewer's finding 4, that the derived-project rules had never run on a real derived tree. This record follows `.claude/skills/derivation/SKILL.md` once, by hand, from template commit `dbb89c1` into a scratch copy, for an invented project called `Trial` whose first module, `Billing`, is the pinned exemplar module from `tests/StarterApp.Tests/SyntheticModules/Modules/Billing` promoted into production code. It says, step by step, what the skill said, what had to be done, and where the skill, the pruning guide, the tests or the exemplar were silent, wrong or ambiguous. Each such place is a numbered stall (S1, S2 and so on); the "Fixed in the template" section says which commit closes which stall.

The four decisions in the scratch tree were recorded as decided by "Trial Owner", a stand-in name: no person decided them, and the tree was deleted afterwards.

The scratch copy was a `git archive` of the template commit into a new folder under the session's scratch directory, with `git init` and one commit so that `git ls-files` works (the rename rule reads it). Times are wall-clock on a shared Mac whose load average stood between 11 and 27 during the run; the container engine answered slowly for part of the night.

## Step 1: copy and the template commit record

The skill says to copy the template at a known commit into a new repository and write `docs/template-commit.txt`.

Done as said, in 5 seconds: 965 tracked files, and a two-line record with `derived-from` and `last-taken` both `dbb89c1ac06c2200714b82022ce9c9abc27f169d`. No stall.

## Step 2: the rename

The skill says to rename `StarterApp`, `starterapp` and `STARTERAPP_` in paths and text everywhere but the frozen history, re-record the changed migration lines, run `dotnet restore --force-evaluate` and `npm install` in `web/`, then format, build and run every test with the sample still in place.

What it took: 627 paths renamed with `git mv`, 712 text files rewritten with `sed`, the binary `docs/media/starterapp-walkthrough.mp4` renamed by path only. `dotnet restore --force-evaluate` changed nothing, because `sed` had already renamed the names inside the lock files. About 5 minutes for the rename itself, 4 more for format, build and the full test project.

- **S1, silent.** "Starter App" with a space appears in `Directory.Build.props` (company, product, copyright), `README.md` and the OpenAPI title, description and contact in `ServiceCollectionExtensions.cs`. The rename rule compares `StarterApp` without spaces, so a tree that keeps "Starter App" passes it. The trial renamed them anyway.
- **S2, ambiguous.** After the rename, `dotnet format --verify-no-changes` fails on an import-ordering error in `tests/Trial.Tests/Integration/TestFixture.cs`, because `Trial` sorts in a different place from `StarterApp`. The skill says "format", which an agent can read as the verify step the gate runs; the tree needs `dotnet format` (the fixing run) once after the rename.
- **S3, wrong.** The skill says the failing `AppliedMigrationConventionTests` prints the line to re-record for a renamed script. For a script that is already recorded and has changed (`0012_Expand_TenantRowSecurity.sql`, which creates the roles), the test prints "put the change in a new script" and no line. Followed literally, an agent would write a new migration. The trial computed the SHA-256 by hand.

After S2 and S3 were handled: 1,741 passed, 13 skipped, 0 failed in the test project; the AppHost test project 27 passed, 5 skipped. The two `[RenamedProjectFact]` tests ran and passed.

## Step 3: the four decisions

The skill says to put four questions to the person and record each answer in `docs/decisions/` with **Decided by** naming the person. Four files were written in 2 minutes, each taking the template default and naming "Trial Owner". No stall: the folder's README gives the format.

## Steps 4 to 6: the first module, the pruning and the teaching material

The skill keeps these as three steps, but the pruning guide says the sample goes "in one change" with the first module, and none of the derived-project rules can pass in between, so in practice they were one long step: from 22:53 on 11 December to about 02:40 on 12 December, with a web-only part done in parallel from 23:38 to 00:27.

### The module

The module was promoted from the synthetic exemplar: `src/Trial.Application/Modules/Billing/` with `Contracts`, `Domain`, `Application`, `Data` and `BillingModule.cs`; the migration as `0015_Expand_CreateBillingSchema.sql` with its line in `applied.sha256`; `AddBillingModule()` called from `AddApplication`; endpoints in `src/Trial.Api/Modules/Billing/InvoiceEndpoints.cs`; a row in `ModuleRegistry.Modules`.

- **S4, silent.** The exemplar compiles only with the test project's global usings. Moved into the application project it needs `using Npgsql;` in `BillingModule.cs` and the outbox namespace in `BillingDbContext.cs`.
- **S5, silent.** The exemplar has no validator, no endpoint, no list query and no subscriber. The README says a real module "also has a validator for each command and query, and its endpoints". The trial wrote `IssueInvoiceCommandValidator`, `GetInvoiceQuery` and its validator, a paged `ListInvoicesQuery` and its validator (S16 below), `InvoiceEndpoints`, and a Service Bus subscriber (S11).
- **S12, wrong.** `CqrsConventionTests.CommandHandlers_MustDependOnApplicationDbContext` fails the exemplar's handler, which takes its module's `BillingDbContext`, as the module-authoring skill says it must.
- **S13, wrong.** `CqrsConventionTests.Queries_ReturnReadModels_AndCommands_ReturnDtos` fails the exemplar, whose handlers return the contract record `InvoiceSummary`.
- **S23, wrong.** `NamingConventionTests` requires every command in `Trial.Application.Commands`, every query in `...Queries`, every validator in `...Validators`, and each handler beside its request there. The module-authoring skill puts them in the module's `Application/` folder.
- **S22, collision.** `BillingModuleTests` drops and recreates the `billing` schema in the shared test database. A derived project whose first module is also called Billing loses its real schema for every test that runs after. The trial named its module Billing because the brief said so; a real project could do the same.
- **S24, silent.** The shared fixture's `Respawner` resets only the `public` schema, so a module's tables keep their rows from one test to the next.

### The pruning

Removed: the sample domain (102 files by name, after leaving out four `JobRunRecorder` files the name match caught by mistake, S6), the whole `Trial.Domain` project and its references in the solution, two Dockerfiles, two test projects and the mutation script, `web/src/sample`, the sample's functions, per-person owner scoping, the distributed cache and Redis (AppHost resource, four packages, the Entra hook for Redis and its tests), feature toggles, and the worker's in-process operations with the worker's reference to the application project. Kept with a module consumer: idempotency records (issuing an invoice is a keyed create). Kept as platform: the assistant (its prompt, tools and recordings moved onto the invoice routes), tenant settings, the outbox, payload capture and tenant isolation. A Contract migration drops the four sample tables. Two decision files record the modular monolith (replacing the frozen "Layered monolith" entry) and every capability's decision with its re-add trigger.

- **S6, ambiguous.** The guide's sample list is by name; a file-name match for customer, product and order also catches `IJobRunRecorder`, `NpgsqlJobRunRecorder`, `NullJobRunRecorder` and their test.
- **S7, silent.** The guide says `TenantSettings` moves into "the module that owns the tenant". Billing does not own the tenant and the guide gives no other home. The trial moved it to `src/Trial.Application/Domain/` as the platform's own aggregate.
- **S8, silent.** Owner scoping is used by platform code too: the settings query and command and three assistant queries call `IOwnerOnlyPolicy.GetRequiredScope()` only to require a signed-in caller, and `IdempotencyRecord` takes an `OwnerScope`. `DerivationConventionTests` counts only a module's use, so the capability must go, and those handlers need another caller check. The trial wrote `RequiredCaller.Require(ICurrentUser)`.
- **S9, wrong in effect.** The guide lists the cache and owner scoping as separate candidates, but `CachingConventionTests.CacheableQueries_MustBeOwnerScoped` and `OwnerScopedCacheKey` tie the cache to owner scoping. Pruning owner scoping takes the cache and Redis with it unless the module redesigns cache keys.
- **S10, silent.** The mediator's pipeline types (`IPipelineBehavior`, `RequestHandlerDelegate`) live in `Infrastructure/Caching`; deleting the cache deletes the mediator's extension point. Moved to `Infrastructure/Mediator`.
- **S11, silent.** The sample's two functions are the only Service Bus subscribers. With them gone the module's `invoice.issued.v1` event is published to no subscription (the guide's own discipline 4 forbids that), and the inbox, settlement and inbound capture code have no caller. The trial wrote `InvoiceIssuedFunction` with its subscription and AppHost wiring.
- **S14, compile break.** Rules that are not about the sample anchor on sample types: `ConventionTestBase` on `typeof(Product)` and `typeof(OrderConfirmationEmailFunction)`, `EventContractSnapshotTests` on `typeof(Order)`, and the AppHost's `ServiceBusTopologyConventionTests`, `EndToEndTimerConventionTests` and `PayloadCaptureConventionTests` on sample events and functions. Deleting the sample stops the test projects compiling.
- **S15, compile break.** The consistency cohorts use `typeof(ICacheInvalidator)` and `typeof(ICacheable)`, and `CommandHandlerValidationTests`' fixtures use `ICacheInvalidator` and `OwnerPolicyEvaluationTracker`. Pruning the cache stops them compiling.
- **S16, rules that stop covering.** `DomainConventionTests`, `PersistenceConventionTests` and `AuditTimestampConventionTests` select domain types by the Domain assembly and an `Entities` namespace, and entities by `ApplicationDbContext` alone. A module's `Domain/` folder and its DbContext fall outside them; with the Domain project gone, several fail on an empty set and the rest pass on nothing. The paging rules likewise require at least one paged list query to exist.
- **S17, silent.** The sample's scopes (`customers:*`, `orders:*`, `products:*`) are in the dev realm, the AppHost, `scripts/lib/dev-idp.sh`, the smoke test, the `.http` file, the Aspire end-to-end fixture, the web app's `auth.ts` and the API docs.
- **S18, partly silent.** The assistant's prompt, notes, vocabulary and two of its tools (`find_customers`, `propose_cancel_order`) describe the sample shop; the guide mentions only its "example find and proposal" and their recordings.
- **S19, ambiguous.** The guide says the worker's operations "go with their tests" when no function sends a request. In practice that also meant the worker's project reference to the application, two lines in its Dockerfile, its lock file, most of `WorkerConventionTests`, a row of the recorded-decisions table and a paragraph of the CQRS skill.
- **S20, silent.** `tests/mutation/run-mutation.sh` defaults to mutating `StarterApp.Domain.csproj` and names no module.
- **S21, wrong rule for a prune.** The guide says a migration drops the sample's tables. `MigrationCompatibilityConventionTests` allows `DROP TABLE` only in a Contract script that names the Expand script it completes, and dropping unused tables has no Expand script. The trial's Contract names the module's Expand, `0015_Expand_CreateBillingSchema.sql`, as the change it completes; the guide should say so.
- **S25, silent.** `TeachingMaterialConventionTests` resolves package names through the assemblies in the test output. Removing the Redis package removed the only assembly with an `Aspire` namespace, so `Aspire.Hosting.DevTunnels` (a real package of the repository) and `Aspire.AppHost.Sdk` (named on purpose to say it is not used) became stale names.
- **S26, template-only proofs.** Three tests (six, after the sweep below) prove a rule by pruning the template's sample in memory or by pinning the sample's shapes (`TheRule_ListsEveryTeachingFileThatNamesAPrunedType`, `TheRule_ListsTheExemplarThatNamesAPrunedSupportCapability`, `RealQueryCohort_SubShapeBooleansDoNotReportPinnedShapesAsDivergent`). In a derived project the sample is gone and they fail. They have no meaning there: the real rule runs on the project's own code.
- **S27, blind spot.** `TeachingMaterialConventionTests` does not flag `Order` or `Product` in a code block, because other assemblies have members of those names (`.Order(...)`). A teaching file can keep the sample's entity in an example and pass.

The web part (done by a second agent in the same scratch tree, `web/` only, 49 minutes) found ten more places the guide is silent on: the sample page is the index route, so deleting it breaks the build until a page replaces it; the command palette's "Sample" entry; regenerating `api.generated.ts` needs a running API, so it was edited by hand to the generated shape (unconfirmed against the real OpenAPI document); the scope list in `auth.ts` must change with the AppHost's; the web assistant carries the same two sample tools as the server; `journeys.ts` is all sample; record pickers in `assistant-form.tsx` point at sample routes; five more test files borrow sample routes; six e2e specs, the fixtures, the screenshots and the walkthrough drive the sample; and `web/README.md` describes it. Afterwards `npm ci`, `format:check`, `lint` and `typecheck` passed and `npm test` passed 739 of 739; the e2e specs typecheck and were not run.

### The teaching material

`TeachingMaterialConventionTests` listed 84 stale names in 20 files. The trial rewrote them onto the module rather than adding them to the illustrative list: the CQRS, DDD, API-design, data-access, technology-stack, module-authoring, skill-authoring, architecture-review and testing skills and references, `.claude/rules/backend.md` and `recorded-decisions.md`, the two reviewer agents, and the three handler and configuration exemplar READMEs (re-pinned on `IssueInvoiceCommandHandler`, `GetInvoiceQueryHandler`, `ListInvoicesQueryHandler`, `InvoiceConfiguration` and `OutboxMessageConfiguration`, with the cohorts' `ExemplarTypeNames`). The owner-scoping reference was deleted with the capability.

### Finishing the hand run

The integration tests that still failed were moved onto the module or the platform: the row-security tests onto `tenant_settings` (the worker holds no grant on a tenant table once the sample's are gone, so its read is now refused, and the inbox test grants it SELECT for its own run); `DbUpApiTests`, the bearer, browser-session, IdP-outage and OpenAPI tests onto `/api/v1/settings/appearance`; the payload-capture tests onto issuing an invoice; the assistant tests onto the invoice routes, with their four recordings rewritten (none captured live). `OwnershipDdlTests` went with owner scoping. The `OutboxProcessorTests` case passed when rerun alone on a quiet machine. A third agent, limited to `tests/k6/`, `dast/` and the smoke test, moved the perf and security harness onto invoices in 6 minutes and found seven more silences (K1 to K7): the guide names the seeds and the smoke sections but not the k6 scripts, their lib, the committed baseline (a run of the sample, deleted), the DAST probe, plan and regression tests or the READMEs; "recalibrate, don't delete" gives no rule for thresholds whose endpoints are gone (kept on the renamed endpoints, not recalibrated); the load test's contention scenario has no updatable row the k6 user may write (removed; `OptimisticConcurrencyIntegrationTests` still covers the 409); the DAST probe's owner and delete checks have nothing to run against; Redis in the perf runner; and a shared helper left dead. k6, the DAST runner and the smoke test were not run (they need docker, k6, ZAP and a stack).

Then, on the hand tree: `dotnet format --verify-no-changes` clean, the build without errors, the test project 1,263 passed, 0 failed, 6 skipped (the template-only proofs), the AppHost tests 27 passed and 5 skipped (the opt-in Aspire facts), and the web checks as above. Every `[DerivedProjectFact]` and `[RenamedProjectFact]` ran.

- **S28, found when the hand run's changes were replayed onto the fixed template.** `DerivedProject_WithAModule_MustNotKeepTheSampleDomainProject` failed after `git rm` had deleted the Domain project, because the earlier build left its `bin` and `obj` folders and the rule looked for the folder.

## Fixed in the template

One commit each, on branch `trial-derivation`:

| Commit | Closes |
|---|---|
| `893cfeb` The changed-migration failure prints the line a derivation re-records | S3 |
| `1e36149` Proofs over the sample skip in a derived project, under TemplateOnlyFact | S26 and the reviewer's finding on `TeachingMaterialConventionTests`; the guide and the skill say what happens to each kind of test |
| `70829a3` The structural rules find the domain by namespace, not by the sample's types | S14, S16 (partly) |
| `2749de5` The consistency cohorts survive pruning the cache and reach a module's configurations | S15 |
| `3c1e52e` The CQRS and naming rules accept a module laid out as the module skill says | S12, S13, S23 |
| `f07dbd7` The pinned module's tests run in a database of their own, and a reset clears module schemas | S22, S24 |
| `2dd94ad` The pinned module compiles unchanged when promoted into the application | S4 |
| `2db4267` The teaching rule knows the repository's package ids as names | S25 |
| `fe2917e` Platform tests prove the platform on its own table and route, not the sample's | part of the test sweep |
| `4891d44` The pruning guide and the skill say what the trial derivation had to find out | S1, S2, S5 to S11, S17 to S21, W1 to W10, K1 to K7 |
| `d37fab8` Taking later template commits carries binary files and the right tracker entries | the reviewer's four gaps in that section |
| `e53b96e` The Reconstitute proof is template-only too | the test sweep |
| `d24d6ca` The sample Domain project rule looks for the project file, not the folder | S28 |

Not fixed here, each an open tracker entry: the four rules that still check only the Domain project or `ApplicationDbContext` (the rest of S16, `docs/tracker/open/2026-12-12-module-domain-escapes-some-domain-rules.md`) and the teaching rule's blind spot for `Order` and `Product` (S27, `docs/tracker/open/2026-12-12-teaching-rule-misses-sample-names-shared-with-members.md`). Inherent to deriving, not fixable in the template: the first module, the pruning and the teaching rewrite are design and prose, written by whoever derives.

The later-commits fixes were tried by hand: a scratch template repository with a second commit that changed `docs/media/starterapp-walkthrough.mp4` and a lock file, and a renamed copy of the first commit. The skill's old command failed on the video ("patch does not apply"); with `--binary` the video applied under its renamed path, byte for byte; with the lock files excluded, no lock hunk arrived.

## Second walk, on the merged session-encryption and two-issuer work

On 12 December the walk was repeated from the merge of this work with browser session encryption and the API trusting more than one issuer. The prune and teaching steps were re-walked by the skill and the guide onto the new code; three stalls were found and fixed (S29 was about the replay script and went with it):

| Commit | Closes |
|---|---|
| `5224869` The two-issuer tests prove identity on the platform's route, table and scopes | S30: the new identity tests called `/api/v1/products` and `/api/v1/customers`, read the `customers` table and guarded stand-in routes with `orders:*`; they now use the settings route, `tenant_settings` and the settings scopes. The two facts that prove owner scoping and a keyed create across issuers stay on the sample |
| `1d6ab43` The session-encryption facts read through the settings route, not the sample's | S31: two new browser-session facts read `/api/v1/products` |
| `2870dd0` The pruning guide says what of the session, Key Vault and two-issuer work stays | S32: the guide was silent on whether the new work was sample or platform, on the second dev realm's sample scopes, and on the new tests tied to owner scoping and the keyed create |

On the re-walked tree the fast suite passed with all 15 derived-project facts run (1,099 passed, 6 template-only skipped). The full run then found S31; with it fixed in the tree, the run was stopped there by the decision below, so no full totals on the merged tree are claimed.

## A script that replayed this walk, built and removed

A script and a CI job that replayed this walk, mechanising the copy, the rename and the decisions and replaying the module, the pruning and the teaching steps from patches recorded from it, were built on 11 and 12 December 2026 and removed on 12 December by the owner's decision (`docs/decisions/2026-12-12-the-fresh-derivation-is-walked-by-hand-not-replayed.md`), by revert, so the history shows them. The recordings stopped applying at the first merge that touched files they patched; real derivations of ten products have gone smoothly; what was worth keeping is this walk and the fixes it found. The fresh path is therefore proven by this one recorded walk and by the derived-project tests in each real derived project, and is not re-run automatically.

## Totals

| | Wall clock |
|---|---|
| Hand run, copy to a derived tree with every check green | about 8 hours across two days, including an hour lost to an expired login and the container engine answering slowly under a load average of up to 34 |

In the hand-derived tree: the test project 1,263 passed, 0 failed, 6 skipped; the AppHost tests 27 passed and 5 skipped (the Aspire end-to-end facts, not opted into); the web app's format check, lint and typecheck clean and its 739 tests passed. The 15 derived-project facts (8 in `ModuleConventionTests`, 4 in `DerivationConventionTests`, 3 in `DerivationRecordsConventionTests`) all ran and passed; the 6 skipped are the `[TemplateOnlyFact]` proofs, each with its reason. In the template the same 15 are skipped and the 6 run.

Stalls found: 28 in the first walk (S1 to S28), 10 in the web part (W1 to W10), 7 in the perf and security harness (K1 to K7) and 3 in the second walk (S30 to S32). Fixed in the template: all but the two tracked above.
