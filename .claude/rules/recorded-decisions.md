---
paths:
  - "src/**"
  - "dev/**"
  - "web/src/**"
  - "Directory.Packages.props"
  - "docs/DECISIONS.md"
  - "docs/decisions/**"
---
# Recorded decisions

Moved from `AGENTS.md` unchanged.

Each of these was chosen against a reasonable alternative and carries a **re-add trigger** — the specific fact that would justify revisiting it. Full rationale in [`docs/DECISIONS.md`](docs/DECISIONS.md) (frozen on 2026-12-01) and, from then on, one file each in [`docs/decisions/`](docs/decisions/README.md); don't reverse one without hitting its trigger. A new decision, or one that reverses an old one, is a new file there, never an addition to `docs/DECISIONS.md`.

| Decision | Re-add trigger |
|---|---|
| Exceptions are the app-wide error model — no `Result<T>`/ErrorOr | A component with expected, frequent, locally-handled failures may use `Result<T>` internally, never across the mediator/endpoint boundary |
| The domain event *is* the wire contract — no separate `IIntegrationEvent`, no in-process dispatcher | A domain event needs a property the external contract shouldn't carry, or you need a same-transaction in-process reaction |
| One `domain-events` topic: it carries one kind of message (domain events) from one sender (the outbox); each consumer is a subscription with a correlation filter per event type | A second kind of message: commands go on a queue, events from or for another system get their own topic; or an event type needing its own topic settings, or modules becoming separate deployables |
| Payload capture runs as the *first* middleware, ahead of exception handling and rate limiting | None — moving it behind the rate limiter blinds the audit trail to rejected traffic and needs a new recorded decision |
| Every project, the AppHost and its tests included, restores from a committed `packages.lock.json` (the exemption ended with Aspire 17: `docs/decisions/2026-12-11-the-apphost-projects-take-lock-files.md`) | A lock file of either AppHost project that names a runtime identifier, or a locked restore that passes on one platform and fails on another |
| NuGet signature validation is deliberately off; feed restriction + lock hashes cover it | A clean-cache Linux restore passes across the full package set with `trustedSigners` enabled |
| Reads go through Dapper on a transient `IDbConnection`, not EF Core raw SQL (`SqlQuery<T>`/`FromSql`) | A requirement that *all* SQL flow through EF interceptors/diagnostics, or Dapper blocking a .NET/Npgsql upgrade — converge in one change that also rewrites `DapperConventionTests` |
| Service Bus subscribers get no ordering guarantee (`maxConcurrentCalls: 16`, no sessions) | — subscriber implementations must tolerate out-of-order delivery |
| Dapper reads retry through the hand-rolled `PostgresRetryPolicy` with a total delay budget, not Polly | Polly gains a total-delay budget, or the read path needs a second resilience concern (breaker, hedging) |
| The `Consistency/` test suite is advisory and human-read; builds never gate on a distance | Two consecutive dated reviews record that no report line informed a finding |
| Managed identity everywhere when published: Seq is not published, Redis becomes Azure Managed Redis (keys disabled), Keycloak's admin password is a generated secret | None — a dependency that cannot take a managed identity is replaced or dropped, never given a key |
| Published, the database takes no connection from all of Azure: public network access off, no firewall rule, the apps reach it through a private endpoint in the Container Apps environment's network (`docs/decisions/2026-12-12-the-published-database-takes-no-connection-from-all-of-azure.md`) | None for an allow-all rule; a client outside the network gets a rule for its own address with its reason, or a peering |
| The browser holds no token: the API signs it in as a confidential client, keeps the tokens in its session store and gives it an `HttpOnly`, `SameSite=Strict` session cookie; `BrowserSessionMiddleware` turns the session into the bearer header before authentication, so the bearer path is the only one | A second API behind the same browser session, or an API that must not hold a client secret: then a separate session host |
| Browser sessions live in Postgres: their own keyed `IDistributedCache` (`BrowserSessionStore.CacheServiceKey`), `Microsoft.Extensions.Caching.Postgres` over the process data source and the UNLOGGED `browser_sessions` table (migration 0014, `CreateIfNotExists` false, the API's grant only); Redis holds only the by-id query cache | Tokens must never touch disk, or session reads show in the database's load: then register a Redis cache under the same key |
| Browser session entries are encrypted at rest in `BrowserSessionStore` with Data Protection (one purpose for sessions, one for sign-ins); deployed, the key ring is a blob wrapped by a Key Vault key, and the API refuses to start without `Identity:Session:KeyRing:BlobUri` and `Identity:Session:KeyRing:KeyVaultKeyUri` (`docs/decisions/2026-12-12-browser-session-tokens-are-encrypted-at-rest.md`) | None for dropping it. A session store read by something other than the API, or a compliance rule Data Protection's algorithms or key lifetime cannot meet: then another envelope, never none |
| The API trusts each configured issuer by kind of user (`Identity:Issuers:<name>`, or the flat `Identity` settings as one issuer): one bearer scheme per issuer and a policy scheme that forwards on the token's `iss`; every issuer but the default one stores its subjects as `<name>#<sub>` (`docs/decisions/2026-12-12-the-api-trusts-one-issuer-per-kind-of-user.md`) | A provider that must re-issue or federate the other's tokens, an issuer whose subjects collide with the qualified form, or a requirement that one person signs in through two issuers as one owner |
| The worker sends the application's requests through the mediator in its own process (`IWorkerOperations`), never over HTTP to the API and never with SQL of its own on the application's tables (the retention purges excepted: each deletes through a named cross-tenant policy, listed in `CrossTenantPolicies`); `src/StarterApp.Application` holds what both hosts run, the web host keeps `Program.cs` and the endpoints, and the worker's login holds only `WorkerGrants` | None — a request the worker needs is a method on `IWorkerOperations`, an entry in `WorkerRequests` and `WorkerGrants`, and a case in `WorkerOperationsTests` |
| Tenant isolation is the database's: forced row-level security on every table with a `tenant_id`, the API and worker on logins that cannot bypass it, the tenant bound on every connection open; never pruned in a multi-tenant product | None — a deployment that cannot give the API a login of its own is not supported |
| The Entra token is the database credential in every process; a password-less connection string means the hosting identity (the named user, or the token's own principal when none is named), and raw `new NpgsqlConnection` / `UseNpgsql(string)` are banned | A PostgreSQL host with no Entra support (self-hosted) — already handled: a string with a password is used as given; never add a second credential mechanism |
