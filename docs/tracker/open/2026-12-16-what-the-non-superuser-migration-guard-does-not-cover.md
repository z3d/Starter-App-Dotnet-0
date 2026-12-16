# The non-superuser migration guard leaves four things uncovered

- **Found:** 2026-12-16
- **Who can move it:** an agent for the first two; the owner for the last two
- **Waits on:** nothing for the first two; a first deployment to a managed server for the last two

The integration fixture migrates as a login set up as a managed server's administrator is (`docs/tracker/done/2026-12-16-nothing-ran-the-migrations-as-a-login-that-is-not-a-superuser.md`). A review that tried to break it, with experiments on PostgreSQL 16.15 in a throwaway container, found these limits. The experiments were the reviewer's; the code lines were read again before this was written.

- **A trigger that writes a forced table passes when a superuser fires it.** Many tests seed rows through the fixture's superuser connection. A trigger fired by such a row runs as the superuser and is not held to the policy, so the fault shows only when a test fires the trigger as the application's or the migrator's login. The template has no trigger; the data-access skill now says how to test one. Nothing checks that a new trigger has such a test.
- **The other rigs still migrate as a superuser:** the local AppHost, the browser test rig (`web/e2e/run-e2e.sh`), and the DAST and performance rigs. The integration suite covers the scripts; a fault that only those rigs' paths reach would not be seen.
- **Roles someone else made.** `src/StarterApp.DbMigrator/Scripts/0012_Expand_TenantRowSecurity.sql` skips `CREATE ROLE` when the application role already exists, and `ApplicationRoleSetup` then grants it to the logins. On PostgreSQL 16 a login with CREATEROLE may grant only a role it holds the ADMIN option on, which it gets for roles it created. If another administrator made the roles (a second database on the same server, set up by a different administrator), the grant is refused with "permission denied to grant role", and so is the password change on a login it did not make. The test container is always new, so the migrator's login always made the roles and no test reaches this. Whether a deployment meets it is unconfirmed.
- **Extensions.** The login could create trusted extensions (`pgcrypto`, `citext`) in the experiment. A managed server allows only the extensions on its own list; that list is not modelled, and no script here creates an extension. Unconfirmed against a real server.
