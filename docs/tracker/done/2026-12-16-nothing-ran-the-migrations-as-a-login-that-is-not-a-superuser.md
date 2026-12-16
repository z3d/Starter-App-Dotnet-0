# Nothing ran the migrations as a login that is not a superuser

- **Found:** 2026-12-16
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-16

## What was wrong

Found in review. A deployed migrator signs in as a managed PostgreSQL server's administrator, which is not a superuser, while the integration fixture, the browser test rig and the local AppHost all migrate as `postgres`, which is one. A superuser hides two faults that then appear only at the first deployment: a script that stores a custom setting on a function, a role or a database ("permission denied to set parameter" on PostgreSQL 15 and later), and a trigger or helper that writes a table whose row-level security is forced, which the owner is held to and a superuser is not.

Confirmed on 16 December 2026 by searching `src/StarterApp.DbMigrator`: no script and nothing in `ApplicationRoleSetup` stores a custom setting (its two `set_config` calls are transaction-local and set from the client), and no script creates a function or a trigger. So the template had neither fault, and no test that would have caught one.

The integration fixture now creates a login as a managed server's administrator is (no superuser, no bypass of row-level security, CREATEDB and CREATEROLE, a member of a stand-in for the provider's administrator group, which owns the database) and runs the whole migration set and the role set-up as it. The superuser is kept for creating that login, for the tests' own set-up and cross-tenant checks, and for the reset between tests, which needs `session_replication_role`. With that change the whole suite passed unchanged: the guard found nothing to fix in the template.

`MigratorLoginTests` holds it, written from the rule by a second agent that had not seen the fixture change. Six of its seven cases failed while the migrations still ran as the superuser (the login read as a superuser, the three scratch scripts storing a setting were accepted, the owner's write to a forced table was accepted, the tables were owned by `postgres`) and all pass now. The scratch scripts live only in the test.

A review by an agent that had not seen the reasoning found that `BillingModuleTests` still migrated its own database, ran the module's script and ran the role set-up as the superuser, and that `MigrationTransactionTests` made its scratch databases as one. Both now use the migrator's login. It also showed the attribute test would not notice a predefined role or a parameter privilege given to the login later; `TheMigratorLogin_HoldsNoPredefinedRole_AndNobodyHoldsAPrivilegeOnAParameter` was added by the fixture's author for that and seen to fail with `pg_monitor` granted. What the guard still does not cover is in `docs/tracker/open/2026-12-16-what-the-non-superuser-migration-guard-does-not-cover.md`.

Not changed: the local AppHost, the browser test rig and the DAST and performance rigs still migrate as the container's superuser. The rule is in `.claude/skills/data-access/SKILL.md`.
