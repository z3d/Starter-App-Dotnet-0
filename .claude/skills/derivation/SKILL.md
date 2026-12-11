---
name: derivation
description: Deriving a new project from this template, and taking later template commits into one - the copy, the rename of every StarterApp and starterapp name (database roles included), the template commit record, the four decisions only a person can make, the first module, the pruning, and rewriting the skills and exemplars onto the project's own code. Use when someone asks to start, derive, fork or spin up a project from the starter, to rename the template, or to sync or merge the template into a derived project.
user-invocable: true
---

# Deriving a Project

Which parts apply: a **new derivation** follows the rules, the order of work and the four questions, in that order, keeping the build and tests green after each step. An **existing derived project** taking later template commits follows the rules and "Taking later template commits"; the order of work is done, apart from any step its records show was never done. Each step is held by a test that is skipped in the template and runs in the derived project, so a step left undone fails the build rather than going unnoticed.

## The rules

- **A derived project is the template renamed, never a template with a new folder name.** Every `StarterApp` and `starterapp`, in any case, in a tracked file's path or text becomes the project's name, except in frozen history (`docs/DECISIONS.md`, `docs/ARCHITECTURE_REVIEW.md`, `docs/reviews/`, `docs/tracker/done/`). A project with frozen history of its own (a history folder under docs, say) adds each file or folder to `DerivationRecordsConventionTests.FrozenHistory` with its reason, beside `KeepsTheTemplateName`.
- **The migration scripts are renamed in place, once, at derivation.** `0012_Expand_TenantRowSecurity.sql` creates the roles `starterapp_app` and `starterapp_worker` that `ApplicationRoleSetup` grants and `DatabaseLoginGuard` relies on. No database of the new project has run the scripts yet, so rename them with everything else and re-record each changed script's line in `src/<App>.DbMigrator/Scripts/applied.sha256` (the failing `AppliedMigrationConventionTests` prints it). This is the only time a recorded line changes. Once any database of the project has run them, a role is renamed only by a new migration (`ALTER ROLE ... RENAME TO`), and the old scripts go in `KeepsTheTemplateName` with that reason.
- **Record the template commit.** `docs/template-commit.txt` holds two lines, `derived-from: <hash>` and `last-taken: <hash>`, both the template commit copied. Change `last-taken` in the same change that takes later template commits, and never change `derived-from`. A project derived before this record existed takes `derived-from` from its own derivation record or from the template commit its first commit was copied from; only when neither can be found does the file say `derived-from: unknown`, with one line `unknown-because: <where you looked>`, the one form the test accepts in place of a hash.
- **Four decisions belong to a person, not an agent.** Ask them before the first module and record each answer (below).

## Order of work

1. **Copy** the template at a known commit into a new repository and write `docs/template-commit.txt`.
2. **Rename** file and folder names and contents: `StarterApp` to `<App>` (the solution, projects, namespaces, `Projects.StarterApp_*`), `starterapp` to `<app>` (the database roles and logins, the `starterapp.*` settings names in `ApplicationRoleSetup`, the Keycloak realm and its session client, the web package), and `STARTERAPP_` to `<APP>_` (environment variables). Re-record the changed migration lines, run `dotnet restore --force-evaluate` and `npm install` in `web/` so the lock files carry the new names, then format, build and run every test with the sample still in place. `DerivationRecordsConventionTests` lists any file still naming the template.
3. **Put the four questions to the person**, each with the template's default below, and record each answer as its own file in `docs/decisions/` in that folder's format, named `YYYY-MM-DD-<topic>.md` where the topic is identity-provider, secret-store, payload-archive or session-storage, with **Decided by** naming the person. An agent never decides these, and "delegated" fails the test.
4. **Write the first module** with the `module-authoring` skill.
5. **Prune** in the same change, by `docs/DERIVATION-PRUNING.md`.
6. **Rewrite the teaching material** onto the project's own code: `TeachingMaterialConventionTests` lists each skill, rule, agent and exemplar that still names a pruned type or file. Re-pin the handler exemplars (`docs/exemplars/*/README.md` and `ExemplarTypeNames` in the cohorts under `tests/<App>.Tests/Consistency/`) onto the module's handlers.

## The four questions and the template's defaults

| Question | The template's default, and what it means |
|---|---|
| Identity provider | A Keycloak built from the committed dev realm, whose users have well-known passwords and a fixed `amr` that passes every second-factor check. Publishing refuses to run unless `DEPLOY_ACK_DEV_IDP=true` says the deployment is a test environment. The API trusts one issuer unless the project lists several under `Identity:Issuers` (one per kind of user, such as staff and customers); the answer names each provider, which is the default issuer, and per issuer the audience, where the tenant comes from, the scope and second-factor claims and the routes it may call (`docs/runbooks/two-issuers.md`). |
| Secret store | None. Published, the API, the worker and the migrator reach PostgreSQL, Redis, Blob Storage and Service Bus with managed identities and hold no password (the generated database passwords exist only when the stack runs locally); Keycloak's generated admin password is a Container App secret; the browser session's client secret is a plain environment variable on the API from `Identity:Session:ClientSecret`, and when that is not set the AppHost passes a fixed development value, even when publishing. |
| Payload archive | Every HTTP request and response body of a JSON or plain-text content type (other bodies are recorded without their content; the health probes and the web app's own pages are not recorded) and every Service Bus message the outbox sends or the worker receives is written to Blob Storage, with the caller's subject and tenant. An HTTP body is cut at 1 MiB (`PayloadCapture:MaxPayloadBytes`) and marked truncated; a Service Bus message is kept whole. In an archived body only secrets are masked (`PayloadSecretMasker`): a field whose name looks like a password, token, API or private key, PIN, one-time code, card number or security code, or is `authorization`, and any number that passes the card-number check. A body keeps personal data, such as names, email addresses, phone numbers, addresses and dates of birth, in full. In an archived query string, a parameter whose name looks personal or secret (`PayloadCaptureOptions.SensitivePropertyNames`: name, email, phone, address, birth, tax, token and the rest) is masked, and so are an OAuth `code` and its `state`. Log lines show only the fields `payload-log-fields.txt` keeps, with email addresses masked, and replace a body that is not JSON with its size and hash. The hourly cleanup deletes everything archived after 30 days (`PayloadCapture:RetentionDays`); until then every payload stays, a deleted customer's included. |
| Session storage | Browser session tokens are kept unencrypted, as JSON, in the UNLOGGED `browser_sessions` table in PostgreSQL, keyed by a hash of the cookie. |

## Which test holds each step

| Step | Test, in `tests/<App>.Tests/Conventions/` |
|---|---|
| Rename complete | `DerivationRecordsConventionTests.DerivedProject_KeepsNoTemplateNameOutsideFrozenHistory` |
| Template commit recorded | `DerivationRecordsConventionTests.DerivedProject_RecordsTheTemplateCommits` |
| The four decisions | `DerivationRecordsConventionTests.DerivedProject_WithAModule_RecordsThePersonsDecisions` |
| Module rules | `ModuleConventionTests` |
| Pruned | `DerivationConventionTests` |
| Teaching material rewritten | `TeachingMaterialConventionTests` |

## Taking later template commits

The template has no version tags and no changelog: its commit messages and the decision, runbook and tracker files they add are the record (`docs/decisions/2026-12-11-no-version-tags-or-changelog.md`). Take them on a branch of the project's own.

1. **See what changed.** Add the template as a remote once (`git remote add template <url>`), then `git fetch template`. Read `last-taken` from `docs/template-commit.txt` and list the commits since: `git log --reverse --date=short --format='%h %ad %s' <last-taken>..template/main`. Read each commit's message, and every file the range adds or changes under `docs/decisions/` and `docs/runbooks/` (`git diff --stat <last-taken> template/main -- docs/decisions docs/runbooks`), before changing anything. A runbook written for a change (`docs/runbooks/ci-test-split.md`, `docs/runbooks/worker-in-process.md`) is the procedure for that change, and its steps come before the ones below.
2. **Bring the change in as it was.** A project copied without the template's history takes the range's diff with the names renamed and leaves what does not apply as `.rej` files: `git diff <last-taken> template/main -- . ':!docs/DECISIONS.md' ':!docs/ARCHITECTURE_REVIEW.md' ':!docs/reviews' ':!docs/tracker' | sed -e 's/StarterApp/<App>/g' -e 's/starterapp/<app>/g' -e 's/STARTERAPP_/<APP>_/g' | git apply --reject`. A project that kept the history runs `git merge template/main` instead. Either way the first commit is the template's change, with conflicts settled only as step 3 says, and its message names the range; every other change the project needs follows in a commit of its own that says why (`AGENTS.md`, "A port copies first").
3. **Settle each conflict by these rules.**
   - A template sample file the project deleted at pruning stays deleted. Apply its change to the project's own equivalent (the module's handler, endpoint, test or page that took its place), or drop it when it touched only the sample, and name which in the commit.
   - A `StarterApp`, `starterapp` or `STARTERAPP_` name left in a brought-in path or file is renamed; `DerivationRecordsConventionTests` lists any.
   - A lock file is never merged by hand. Take the template's package versions in `Directory.Packages.props` where the project has not chosen its own, then run `dotnet restore --force-evaluate`, and `npm install` in `web/`, and commit the regenerated files.
   - A migration script the template adds takes the project's next number after its own scripts, with its line in `src/<App>.DbMigrator/Scripts/applied.sha256` from the failing `AppliedMigrationConventionTests`; a script the project's databases already ran is never edited.
   - Teaching material the project rewrote onto its own code keeps its text; a new rule or trap from the template is added, rewritten onto the project's code.
4. **Adapt the synthetic modules once.** `tests/<App>.Tests/SyntheticModules/` is compiled with the tests and assumes the template's own base types: a string tenant (`Invoice.TenantId`, `InvoiceConfiguration`'s `tenant_id`, `InvoiceIssuedDomainEvent.TenantId`, the handler's `ICurrentUser.TenantId`), and the outbox mapped and the interceptors added in `BillingDbContext` and `BillingModule`. A project whose modules have a base DbContext or tenant type of its own moves those few lines onto its own types the first time it takes the folder, and keeps them through later merges as any other file it adapted (`docs/exemplars/modules/README.md`).
5. **Run the whole gate**, as `.githooks/pre-push` does: `dotnet format --verify-no-changes`, `dotnet build`, `dotnet test` for every test project with the container engine up, and the web app's checks. Then do what the derived-project tests ask. The template's CI never ran them against the project's own tree, and three of them are skipped in the template: `DerivationConventionTests` (a sample type or an unused support capability brought back), `TeachingMaterialConventionTests` (new teaching text naming a pruned type), `ModuleConventionTests` and `DerivationRecordsConventionTests`. A rule the range added or changed may apply to the project for the first time: `git diff <last-taken> template/main -- tests | grep -E 'DerivedProjectFact|RenamedProjectFact'` lists them, and each is met in this change, not skipped. If the project has no `docs/template-commit.txt` or not all four decisions yet (it was derived before they were asked for), write the record and put the questions to the person now, as a new derivation would.
6. **Record it.** Set `last-taken` to the newest template commit taken, in the same change, and never change `derived-from`. The change's message or pull request lists the range and each commit skipped or adapted, with why. A template decision the project does not take is a decision file of the project's own that says so.

## Related skills

- `module-authoring` — the first module, and any later one
- `skill-authoring` — rewriting a skill onto the project's code
