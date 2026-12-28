# Pruning a Derived Project

This template ships deliberately heavy: the sample domain teaches the patterns, and the
convention fleet is the product. **A derived project MUST prune.** Once it is derived, anything
that was there only to teach is vestigial, and vestigial code misleads the agents that maintain
the project: they copy its shapes, keep its rules, and route new work through it.

Pruning is one step of deriving a project; the whole order of work (copy, rename, record the template
commit, the four decisions only a person makes, the first module, this pruning, the teaching material)
is in `.claude/skills/derivation/SKILL.md`. Nothing replays that order of work automatically: the derived-project
tests hold each step in the derived project itself, and the path was walked once by hand, with every stall fixed
(`docs/reviews/REVIEW-2026-12-12-trial-derivation.md`).

## When

- **At the first module, the sample goes, whole.** The first module is written by
  `.claude/skills/module-authoring/SKILL.md`: its folder is
  `src/<App>.Application/Modules/<Name>/{Contracts,Domain,Application,Data}`, it gets a row in
  `ModuleRegistry.Modules`, and from that commit `ModuleConventionTests` holds it (the module rules
  ship with the template, skipped until a module exists). The day that module
  lands under `Application/Modules/`, the Customer/Product/Order sample is removed end to end in one
  change: entities, events, handlers, endpoints, EF configurations, Functions and their
  subscriptions, tests, k6 and DAST seeds, the sample sections of `scripts/smoke-test.sh`, reporting
  SQL, a migration dropping its tables, and
  every rule, skill and doc that described only the sample. It is not "replaced module by
  module" and it is not kept as a reference: the template is the reference. The
  `<App>.Domain` project goes with it, whole: the base types it built on are in
  `<App>.SharedKernel`, and a project named Domain with no domain in it reads as anemic or
  vestigial to the next reader.
- **In the same change, every support capability is decided.** Owner scoping, the distributed
  cache and Redis (only the by-id query cache uses it; browser sessions are in the database), feature toggles and the rest either have a module consumer or are removed
  with a re-add trigger. None is left in place waiting for a use. Tenant isolation is not one of
  them (below).
- **The decision record stops calling the project a layered monolith.** `docs/DECISIONS.md`
  carries "Layered monolith, not a modular monolith (design on file, not adopted)", which is
  true of the template and its sample. The first module meets its re-add trigger, so in the same
  change a new file in `docs/decisions/` replaces it (its `Replaces:` line names
  `docs/DECISIONS.md` and the entry's title, so a search for the title finds both) and records the
  project as a modular monolith (one schema and one `Contracts/` namespace per module, held by
  `ModuleConventionTests`, the rules listed in the module-authoring skill), the alternative rejected
  and its own re-add trigger. Left unreplaced,
  the entry tells the next reader the opposite of what the code does; derived projects carried it
  for weeks before anyone noticed.
- **The template's rules become the project's rules only where they fit.** The template's
  "a seam with one implementation is an exemplar" rule protects the template's teaching seams.
  In a derived project a seam stays only when it is a real boundary (a module's `Contracts/`
  interface) or a module uses it.

`DerivationConventionTests` enforces the first two mechanically: in the template its rules are skipped as not
applicable (no modules), and in a derived project it fails from the first module until the sample types, the
`<App>.Domain` project, any unused `ICacheable` / owner-scoping markers and the web app's sample page
(`web/src/sample`) are gone. Once the sample is deleted, `TeachingMaterialConventionTests` fails and lists every
skill, rule, agent and exemplar that still names one of its types, handlers, endpoints, configurations, tests or files, in backticks or in a code block: those are the teaching files to rewrite onto
the first module.

## What happens to the tests

At the first module every test in the template falls into one of four kinds, and each kind has one fate:

- **The sample's own tests** (`tests/StarterApp.Tests/Domain/` for its entities, `Application/Commands/`, the sample's validator, API and fuzz tests, `TestBuilders/`) are deleted with the sample.
- **The tests of a pruned support capability** (its convention tests and the facts in `CqrsConventionTests`, `DomainConventionTests` and `PersistenceConventionTests` that hold it) are deleted with the capability.
- **A proof over the template's sample** carries `[TemplateOnlyFact]`, the mirror of `[DerivedProjectFact]`: it shows a rule biting by pruning the sample in memory or by pinning the sample's shapes, and in a derived project it is skipped with the reason "it proves a rule on the template's sample, which the first module pruned". The rule it proves still runs on the project's own code. Such a fact is neither deleted nor rewritten.
- **A test of shared code that borrows the sample's types, routes or fields** is moved onto the module in the same change, never deleted (the table below names the ones known).

## The discipline

1. **Every removal gets a named, falsifiable re-add trigger, recorded in the fork's
   architecture review.** "Re-add owner scoping when a second brand onboards" is a trigger;
   "re-add if needed" is not. A removal without a trigger is a deletion nobody can ever
   safely reverse.
2. **Check human and ops consumers before removing support artifacts.** Code searches find
   code consumers; they do not find the support engineer who greps the audit feed every
   morning. Ask the people who operate the system before deleting anything they might read —
   one derivation removed its audit feed on a zero-code-consumers proof and had to restore it
   because ops read it daily.
3. **A re-add ships as one change.** If a pruned capability comes back, it returns complete
   (code + tests + conventions + docs) in a single reviewed change — not as a drip of partial
   restorations that each look too small to review properly.
4. **Never leave an event published with no subscriber.** A real broker discards an unmatched
   publish instantly while the outbox row reads processed: a silent shredder, not a backlog.
   This repo pins the rule mechanically (every contract must be covered by a subscription
   filter or an explicit publish-only allowlist entry); keep that convention in forks.
5. **Decide each read-path seam once, at the first module.** Caching and the read-model split
   look removable in a write-heavy slice. Decide deliberately (either a module uses it, or it is
   removed with its trigger) and record it. Don't let a seam rot half-removed.
6. **Never keep a wrong name or shape to keep syncs clean.** A project named for what it no longer
   holds, or a seam kept only because the template has it, costs every reader; a merge conflict
   costs one agent one resolution. Fix the design. A fix that belongs to every derived project goes
   to the template first and comes down on the next sync (the shared kernel split was one); a fix
   that is the derived project's own is made there and its divergence recorded in the fork's
   decisions, so the next sync knows it was deliberate.

## Common prune candidates, with their re-add triggers

| Candidate | Usually safe to prune when… | Named re-add trigger |
|-----------|------------------------------|----------------------|
| Sample domain (Customer/Product/Order) and the `<App>.Domain` project that holds it | required at the first module — it exists to be replaced; `<App>.SharedKernel` stays | n/a (it never comes back) |
| The web app's sample page (`web/src/sample`) and the `Sample` rail item | with the sample domain it drives; the shell, `src/lib/auth.ts`, `src/lib/api.ts`, the generated client, the primitives, the image and the browser-test fixtures stay | n/a (the project's own screens take its place) |
| The smoke test's Products, Customers and Orders sections (`scripts/smoke-test.sh`) | with the sample domain whose routes they call; the token, TLS and health parts stay, and the project's own first read and write take the sections' place | n/a (the project's own routes take their place) |
| Tests that borrow the sample's types, routes or fields to test shared code: `PayloadSecretMaskerTests` (`orderId`), `PayloadCaptureIntegrationTests`, `PayloadCaptureMiddlewareTests`, `ProblemDetailsTests`, `NulCharacterTests` (the records it plants), `TenantIsolationApiTests`, `OptimisticConcurrencyIntegrationTests`, `DomainEventsInterceptorTests`, `DomainEventGuardTests`, `OutboxReplayTests`, `OutboxReplayMessageTests`, `PersistenceConventionTests`' outbox capture, `EventContractSnapshotTests`' representative events, `PayloadFunctionTests`, `WorkerHealthTests`, the AppHost's `ServiceBusTopologyConventionTests` and `OutboxToServiceBusIntegrationTests`, `web/src/lib/resilient-fetch.test.ts` and the other web tests that call a sample route, the assistant's tools, prompt notes, vocabulary and recorded responses, the sample entries in `payload-log-fields.txt`, and `TwoIssuerIdentityTests.TheSameSubjectAndKey_UnderTwoIssuers_AreTwoIdempotencyRecords` (onto the module's keyed create) | moved onto the module's routes and types in the same change, not deleted: they test shared code. The platform's own identity, database and session tests already use `tenant_settings` and `/api/v1/settings/appearance`, which stay | n/a |
| The sample's scopes (`customers:*`, `orders:*`, `products:*`) | with the sample; both dev realms (`<app>-realm.json` and the second issuer's `<app>-customers-realm.json`), the AppHost's session scope list, `scripts/lib/dev-idp.sh`, the smoke test, the `.http` file, the Aspire end-to-end fixture, `web/src/lib/auth.ts` (which `web/src/test/deploy.test.ts` holds to the AppHost's list) and the web fixtures all change to the module's scopes together | n/a |
| The perf and security harness (`tests/k6/`, `dast/`): seeds, scripts, their lib, the k6 baseline, the DAST probe and plan, both READMEs | rewritten onto the module's routes and tables; the perf thresholds are carried to the module's endpoints and recalibrated after its first run, never deleted, and a baseline recorded on the sample is deleted until the first run records the module's | n/a |
| The worker's sample operation (`GetOrderConfirmationAsync`, its `OrderConfirmation`, its entries in `WorkerRequests`, the order tables in `ApplicationRoleSetup.WorkerGrants` and its `WorkerOperationsTests` cases) | with the sample domain; `IWorkerOperations`, `AddApplication`, `AddWorkerOperations` and the settlement of a refusal stay while any function sends a request, and go with their tests when none does: the worker's project reference to the application, its two `COPY` lines in `src/<App>.Functions/Dockerfile`, its lock file, the operation facts of `WorkerConventionTests`, the worker row of `.claude/rules/recorded-decisions.md` and the worker paragraph of the CQRS skill go too | the first function that must change or read the application (`docs/runbooks/worker-in-process.md`) |
| Per-person owner scoping (`owner_subject`, `IOwnerOnlyPolicy`, `IOwnerAuthorizedMutation`) | no module scopes a row to the person who created it, inside a tenant. The settings and assistant handlers call `GetRequiredScope()` only to require a signed-in caller: they keep that check on `ICurrentUser`. `CachingConventionTests` requires every cached query to be owner-scoped, so the distributed cache goes with it unless a module redesigns its cache keys The two-issuer facts that prove the same subject under two issuers is two owners (`TwoIssuerIdentityTests.TheSameSubject_UnderTwoIssuers_IsTwoPeople_ForOwnerScoping`, `TwoIssuerBrowserSessionTests.TheSameSubject_InTwoIssuersSessions_IsTwoPeople`) go with it; the subject's uniqueness across issuers stays proven by the session and identity facts that read `ICurrentUser.Subject` | a module whose rows belong to one person and must be hidden from that person's colleagues |
| Distributed caching | the slice has no cacheable reads. Redis goes with it (the AppHost resource, its packages, `AzureClientAuthentication.ConfigureRedis` and the perf runner's container), and the mediator's `IPipelineBehavior` and `RequestHandlerDelegate`, which sit in `Infrastructure/Caching`, move to `Infrastructure/Mediator` rather than go | first read endpoint with measurable repeat traffic |
| Feature toggles | the fork deploys continuously with instant rollback | first change that needs dark-launch or a kill switch |
| Perf gate thresholds | the fork's SLOs differ | recalibrate, don't delete — a red gate found a real defect here on its first night |

## What stays: the platform's own capabilities

Browser session encryption (`BrowserSessionKeyRing`, its guard, the key ring's Blob and Key Vault resources in the AppHost and `docs/runbooks/session-encryption.md`), the published database's private endpoint, and the two-issuer identity (`Identity:Issuers`, the forwarding scheme, `/api/auth/issuers`, the second dev realm, the web app's sign-in choice, `docs/runbooks/two-issuers.md`) are the platform's, not the sample's: a project with one module keeps them, as it keeps tenant isolation. Only their sample-shaped edges change at the first module: the second realm's scopes (above) and the tests named above.

## Where the first module meets the platform

What the steps above leave to the deriving agent, found by deriving a trial project from the template (`docs/reviews/REVIEW-2026-12-12-trial-derivation.md`):

- **`TenantSettings` stays on the platform** when the first module does not own the tenant: move the aggregate to `src/<App>.Application/Domain/`, keep its table in `public` and its mapping in `ApplicationDbContext`.
- **The module's event needs a subscriber.** The sample's two functions are the only Service Bus subscribers, so pruning them leaves the module's event published to nothing and the inbox and settlement code with no caller. Write the module's first function with its subscription in `ServiceBusTopology` and the AppHost in the same change, or list the event as publish-only with who reads it.
- **The sample's tables are dropped by a Contract script** that names the first module's Expand script as the change it completes (`-- completes: NNNN_Expand_Create<Name>Schema.sql`): `MigrationCompatibilityConventionTests` allows `DROP TABLE` only there, and removing code that read a table has no script of its own.
- **The web app's sample page is its index route** (`web/src/routes/_app.index.tsx`), so the module's first screen replaces it in the same change; the command palette has its own "Sample" entry; `web/src/lib/journeys.ts` and the record pickers in `assistant-form.tsx` are the sample's; `web/README.md`, the e2e specs, the screenshots and the walkthrough drive it. `api.generated.ts` is regenerated with `npm run gen:api` against the running API; with no stack, edit it to the generated shape and let `web/e2e/run-e2e.sh` check it.
- **`tests/mutation/run-mutation.sh`** names the module in `MODULES` and `TESTS_OF`, and its files that round an amount outside `Domain/` in `CALCULATIONS`, and drops the Domain project from `PROJECTS`; `.github/workflows/mutation.yml` gives each of those names to one of its parts, and more parts as the modules outgrow a runner's hour.
- **A name match for the sample's files also catches** `IJobRunRecorder`, `NpgsqlJobRunRecorder`, `NullJobRunRecorder` and their test ("Recorder"); they are the job runs' and stay.

## Tenant isolation is never pruned in a multi-tenant product

Tenant isolation and per-person owner scoping are two different things, and only the second is a prune
candidate. Tenant isolation is the database's: every table of a module that holds a tenant's rows has a
`tenant_id`, a policy whose `USING` and `WITH CHECK` compare it with the session's `app.tenant_id`, and
`ENABLE` and `FORCE ROW LEVEL SECURITY`, made in the same Expand script that creates the table. The API and
the worker sign in as logins that cannot switch it off, and bind the tenant from the validated token (or,
in the worker, from the event) whenever a connection opens. `TenantRowSecurityTests` reads every table from
the catalog and fails one with a `tenant_id` and no forced policy, and one with neither a `tenant_id` nor a
stated reason in `TenantRowSecurityRules.PlatformTables`; it keeps checking after the sample is gone,
because it selects by the rule, not by the sample's names. Removing the sample removes its policies with
its tables; nothing else of this goes.

A project that already had tenant policies written with `USING` alone needs no new policies to take this:
`ALTER POLICY ... WITH CHECK (<the same expression>)` in an Expand script gives the catalog rule the shape
it reads and changes nothing for a caller, since PostgreSQL already applied `USING` to a written row.

A derived project that will only ever serve one business still keeps it. The tenant is then the one
business, bound from the token's tenant claim like any other: the columns, policies and logins cost a
module nothing, and taking a second business later would otherwise mean a migration of every table with
rows in it. The single-tenant decision, if it is ever made, is recorded as a file in the project's
`docs/decisions/` with its date, who made it, and the re-add trigger (a second business, a reseller, or a
second brand on the same deployment), and the policies stay: what changes is only that one tenant exists.
"Not multi-tenant" is never a reason to drop a policy or to list a table with rows in `PlatformTables`.

What is **not** prunable without a recorded decision: the payload capture/audit posture, the
outbox (publish-after-write is how events get lost), validator coverage, and the convention
fleet that enforces whatever subset you keep.
That decision about the payload archive, like the identity provider, the secret store and session
storage, is the person's: the derivation skill (`.claude/skills/derivation/SKILL.md`) has the agent
put all four to them before the first module and record each answer in `docs/decisions/`, and
`DerivationRecordsConventionTests` fails a project with a module until the four are there.

`TenantSettings` (the tenant's colour theme, `/api/v1/settings/appearance`, the Settings page) is
not sample. It sits in `<App>.Domain` only because the template has no module; when that project
goes, the aggregate, its query, command, validators and endpoint move into the module that owns the
tenant, its table into that module's schema, and its convention-list entries move with it.
