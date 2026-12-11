---
name: derivation
description: Deriving a new project from this template, and taking later template commits into one - the copy, the rename of every StarterApp and starterapp name (database roles included), the template commit record, the first module, the pruning, and rewriting the skills and exemplars onto the project's own code. Use when someone asks to start, derive, fork or spin up a project from the starter, to rename the template, or to sync or merge the template into a derived project.
user-invocable: true
---

# Deriving a Project

Each step is held by a test that is skipped in the template and runs in the derived project, so a step left undone fails the build rather than going unnoticed. Do them in this order, and keep the build and tests green after each.

## The rules

- **A derived project is the template renamed, never a template with a new folder name.** Every `StarterApp` and `starterapp`, in any case, in a tracked file's path or text becomes the project's name, except in frozen history (`docs/DECISIONS.md`, `docs/ARCHITECTURE_REVIEW.md`, `docs/reviews/`, `docs/tracker/done/`).
- **The migration scripts are renamed in place, once, at derivation.** `0012_Expand_TenantRowSecurity.sql` creates the roles `starterapp_app` and `starterapp_worker` that `ApplicationRoleSetup` grants and `DatabaseLoginGuard` relies on. No database of the new project has run the scripts yet, so rename them with everything else and re-record each changed script's line in `Scripts/applied.sha256` (the failing `AppliedMigrationConventionTests` prints it). This is the only time a recorded line changes. Once any database of the project has run them, a role is renamed only by a new migration (`ALTER ROLE ... RENAME TO`), and the old scripts go in `KeepsTheTemplateName` with that reason.
- **Record the template commit.** `docs/template-commit.txt` holds two lines, `derived-from: <hash>` and `last-taken: <hash>`, both the template commit copied. Change `last-taken` in the same change that takes later template commits, and never change `derived-from`.

## Order of work

1. **Copy** the template at a known commit into a new repository and write `docs/template-commit.txt`.
2. **Rename** file and folder names and contents: `StarterApp` to `<App>` (the solution, projects, namespaces, `Projects.StarterApp_*`), `starterapp` to `<app>` (the database roles and logins, the `starterapp.*` settings names in `ApplicationRoleSetup`, the Keycloak realm and its session client, the web package), and `STARTERAPP_` to `<APP>_` (environment variables). Re-record the changed migration lines, run `dotnet restore --force-evaluate` and `npm install` in `web/` so the lock files carry the new names, then format, build and run every test with the sample still in place. `DerivationRecordsConventionTests` lists any file still naming the template.
3. **Write the first module** with the `module-authoring` skill.
4. **Prune** in the same change, by `docs/DERIVATION-PRUNING.md`.
5. **Rewrite the teaching material** onto the project's own code: `TeachingMaterialConventionTests` lists each skill, rule, agent and exemplar that still names a pruned type or file. Re-pin the handler exemplars (`docs/exemplars/*/README.md` and `ExemplarTypeNames` in the cohorts under `tests/<App>.Tests/Consistency/`) onto the module's handlers.

## Which test holds each step

| Step | Test, in `tests/<App>.Tests/Conventions/` |
|---|---|
| Rename complete | `DerivationRecordsConventionTests.DerivedProject_KeepsNoTemplateNameOutsideFrozenHistory` |
| Template commit recorded | `DerivationRecordsConventionTests.DerivedProject_RecordsTheTemplateCommits` |
| Module rules | `ModuleConventionTests` |
| Pruned | `DerivationConventionTests` |
| Teaching material rewritten | `TeachingMaterialConventionTests` |

## Related skills

- `module-authoring` — the first module
- `skill-authoring` — rewriting a skill onto the project's code
