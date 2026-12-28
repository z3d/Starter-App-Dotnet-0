# Deploying a build that changes who the database trusts

`docs/DECISIONS.md`, "How a derived project deploys", is the usual order: migrate, start the new revisions at no traffic, probe, shift traffic. That order assumes the build still serving can work against the new schema. One kind of change breaks the assumption, and this page is its order.

## When this page applies

A deployment is **not a rolling one** when its migrations do either of these:

- **Force a tenant policy on a table the serving build reads or writes** (a `Contract` script with `FORCE ROW LEVEL SECURITY`, as `0013_Contract_ForceTenantRowSecurity.sql` does). A build from before the tenant binding sets no `app.tenant_id`, so once the policy is forced it reads no rows and its inserts are refused (42501) until the new build starts.
- **Move the API or the worker to a login of their own** (`DatabaseLogins:Api`, `DatabaseLogins:Functions`). The logins exist only after the migrator has run, and a build that signs in as an administrator is refused at start-up by `DatabaseLoginGuard`.

A derived project meets both the first time it takes "Tenant isolation is held by the database". Any later deployment whose scripts only add (`Expand`) follows the usual order.

## The order

1. **Stop the serving build.** Scale the API and the worker to zero, or take traffic off and stop the worker's triggers. Requests fail for the length of the deployment; say so beforehand.
2. **Run the migrator as the server's administrator, with both logins named.** It runs the scripts, then `ApplicationRoleSetup` restates the grants and creates the two logins: `DatabaseLogins:Api` and `DatabaseLogins:Functions`, each with a `PrincipalId` (the identity's object id) on an Entra-only server, or a `Password` on a local one. Wait for it to succeed.
3. **Start the new build as those logins.** The API's connection string names the API's login and the worker's names the worker's. Neither is the administrator.
4. **Probe before traffic.** The API's `/health/readiness` answers 200 when the database answers and the journal holds every script the build carries; a 503 means one of those two fails. A dependency the API serves through while it is down (Service Bus, the payload archive, Redis) shows in its body as degraded, with the answer still 200. The worker does not degrade: its `/api/health/readiness` answers 200 only when it can read each of its subscriptions and reach the database, and 503 otherwise, because it takes no traffic and a worker that cannot read a subscription cannot do its job (`docs/decisions/2026-12-06-readiness-fails-only-on-the-database.md`). Use these two for the probe before traffic (a slot swap's warm-up path) and for alerts: before traffic, wait for the API's `status` in the body to be `Healthy`; an alert on 503 means the service cannot work, and an alert on a degraded API body means a dependency is down. A probe that restarts or replaces an instance, such as an App Service health check, is given the liveness addresses instead: the API's `/health/liveness` and the worker's `/api/health/liveness`, which check nothing.
5. **Shift traffic.**

## Going back

Moving traffic back to the build before does not work here: that build binds no tenant, or signs in as a login the guard now refuses. Going back is a deployment of its own: stop, restore the database from the backup taken before step 2 (or run a script that takes `FORCE` off, if the logins are the only thing to undo), start the old build. Take the backup first.

## What has not been proven

Against Azure Database for PostgreSQL: that the migrator's Entra administrator may call `pgaadauth_create_principal_with_oid` and grant the roles, and that a token for each identity signs in as the principal it makes. The first deployment checks both. A derived project's first deployment on Azure found the function missing from the application's database (`42883: function pgaadauth_create_principal_with_oid(...) does not exist`), so `ApplicationRoleSetup` now creates the Entra principals over a connection to the `postgres` database before it grants; that Azure installs the function only in `postgres` is that project's reading, not a documented fact.

## Owner tools

A tool that signs in as the tables' owner (the migrator's `replay-outbox` verb, a support script) meets a forced policy like anyone else when the table it reads has a `tenant_id`. The template's outbox has no tenant column, so its replay is unaffected. A derived project that gives the outbox one takes `FORCE` off inside the replay's one transaction, and puts it back in the same transaction.

## What every deployment must provide for browser sessions

With sessions on (`Identity:Session:ClientId` set), the API refuses to start outside Development and Testing unless it has `Identity:Session:KeyRing:BlobUri`, the blob that holds the session key ring, and `Identity:Session:KeyRing:KeyVaultKeyUri`, the Key Vault key that wraps it, and unless its identity may write that blob and wrap and unwrap with that key (`docs/runbooks/session-encryption.md`). The published AppHost provides all four. This is a rolling deployment, not one that needs the order above.

- **The first deployment that encrypts sessions** finds every live session stored as plain JSON. Each reads as no session, is removed, and its person signs in once. While the rollout is under way, a browser that moves back to a revision from before the change is signed out again, since that build cannot read an encrypted entry. Nothing else changes in the environment.
- **Losing the key ring** (the blob deleted, the vault key deleted or disabled, or a role taken away) ends every live session the same way: everyone signs in again. Sessions are the only thing under these keys, so no other data is lost. Never delete an old version of the vault key; keys in the ring name the version that wrapped them.
- **The vault unreachable** when a replica loads the key ring fails that replica's requests that carry a session cookie, and its sign-ins, until the vault answers; nobody is signed out by it.

## The database's network path

Published, the PostgreSQL server accepts no connection from the internet or from the rest of Azure: public network access is off and it has no firewall rule. The API, the worker and the migrator job reach it through a private endpoint in the virtual network the Container Apps environment runs in, and resolve its usual name to that endpoint through the `privatelink.postgres.database.azure.com` zone linked to the network (`docs/decisions/2026-12-12-the-published-database-takes-no-connection-from-all-of-azure.md`).

- **An environment deployed before this change** has no network of its own, and Container Apps cannot add one to an existing environment. The first deployment with the change creates the environment again in the network: plan it as a stop, not a rolling deployment, and take the order at the top of this page if its migrations need it.
- **Anything run from outside the network** (a support query from `scripts/reporting/`, psql from a laptop, a migration run by hand) cannot connect. Run it from a machine in, or peered with, the network, or add a firewall rule for that one address and take it away afterwards. Never add a rule from `0.0.0.0`; `PublishedShapeTests` refuses one in the AppHost.
- **A deployment that cannot use the network** (a policy that forbids private endpoints, a hub-and-spoke network the hosting team owns) must give the apps another private path before they can connect: the environment integrated with the hub's subnet and the endpoint in it, or firewall rules for exactly the environment's outbound addresses (a NAT gateway on its subnet gives it a fixed one). Without one the migrator fails first, with a connection timeout, and the API's readiness answers 503.

## The database's connections

Every API and worker process keeps a pool of its own, and the processes together must ask for fewer connections than the server gives. When a server refuses one (`53300`, "remaining connection slots are reserved" or "too many clients already"), Npgsql takes the server to be down and closes every connection in that pool. All of them are then opened again at once, each new session is slower than a warm one, and a busy process does not recover until the load falls.

- **A process's pool is 40** unless its connection string names a size (`Maximum Pool Size=...`). Two such processes fit a server of 100.
- **Before the first real deployment, work the figure out:** the size, times the most replicas of each app, times two while a rollout runs both revisions, stays under what the server gives an application. The server the AppHost publishes by default (B1ms) gives 35, and the apps publish with no limit on their replicas, for which Container Apps allows 10: the defaults do not fit each other (`docs/tracker/open/2026-12-29-the-published-apps-can-ask-for-more-connections-than-the-server-gives.md`). The figures by size are at https://learn.microsoft.com/azure/postgresql/flexible-server/concepts-limits.
- **A server made larger keeps its old limit.** Azure sets `max_connections` when the server is created; after a change of size, raise the parameter and restart the server before raising a pool.
- **What a pool that is too small looks like:** requests hang and then fail with "The connection pool has been exhausted". A read waits 15 seconds for a connection and is tried again, so one can take over a minute and a half to fail.
