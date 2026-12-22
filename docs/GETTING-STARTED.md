# Getting Started

How to run this template locally for the first time. For the rules of the codebase read
[`AGENTS.md`](../AGENTS.md); for endpoint details and how to mint a dev token read [API-ENDPOINTS.md](API-ENDPOINTS.md).

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- The Aspire CLI, at the same version as the `Aspire.Hosting` packages. It is pinned in
  `.config/dotnet-tools.json` (a convention test holds the two versions equal); `dotnet tool restore`
  installs it for this repository, and `dotnet aspire` runs it. An Aspire 17 C# AppHost needs the CLI's
  bundle for the dashboard and the orchestrator: the AppHost is set to `AspireCliInvocationMode=DnxPinned`,
  so its first build on a machine runs `dnx --yes aspire.cli@<that version> -- setup`, which fetches the
  CLI from nuget.org and unpacks the bundle into `~/.aspire`. Later builds, runs and tests use that
  bundle and need no network for it.
- A container engine: Docker Desktop or Podman. Aspire starts every dependency as a container, and
  the integration tests use Testcontainers.
- Optional: [`act`](https://github.com/nektos/act) to run the GitHub Actions workflow locally
  (flags are in `.actrc`).

## Run the whole stack

```bash
dotnet tool restore
dotnet run --project dev/StarterApp.AppHost
```

`dotnet run` hands the AppHost to the Aspire CLI's `aspire run`, so it runs the stack locally and nothing
else; publishing is `aspire publish` (below).

Aspire is the only supported local orchestration path. There is deliberately no compose file. The
AppHost starts, in dependency order:

| Resource | Role |
|---|---|
| PostgreSQL | Persistence. The `migrator` project runs the DbUp scripts first; the API waits for it to complete. |
| Redis | Distributed cache for by-id queries |
| Azure Storage emulator | Payload archive, audit, and entity-index blobs |
| Azure Service Bus emulator | `domain-events` topic with the `email-notifications` and `inventory-reservation` subscriptions |
| Keycloak | Dev OIDC realm with asymmetric signing, imported from `dev/StarterApp.AppHost/Realms/` |
| Functions container | `StarterApp.Functions` Service Bus subscribers in the Azure Functions isolated-worker image |
| Seq | Structured log sink |
| `api` | The Minimal API plus the outbox processor |

The Aspire dashboard URL is printed on start-up (the port is dynamic). It shows every resource's
health, logs, traces, and endpoints. The Scalar API reference is at `/scalar` on the API
endpoint in Development.

The Functions image is published for `linux/amd64`; on Apple Silicon it runs under emulation and
starts slowly. It is ready when its `/api/health/readiness` answers 200; a 503 names the subscription or the
database it cannot reach. Its `/api/health/liveness` answers 200 as soon as the host runs, and checks nothing. If the Service Bus emulator crash-loops or a container is stuck, follow
`.claude/skills/development-workflow/SKILL.md`.

To run the API with two issuers, as a project whose staff and customers sign in with different
providers would, set `Identity__SecondRealm=true` in the environment of that command. The API then also trusts the
`starterapp-customers` realm (user `dev-customer`, password `dev-password`), and the web app's
sign-in offers both. Without it, the stack trusts the `starterapp` realm alone, as it always has
(`docs/runbooks/two-issuers.md`).

Pass `--devtunnel` (or set `ENABLE_DEV_TUNNEL=true`) to expose the API through a dev tunnel for
webhook or mobile testing. The tunnel is never registered unless explicitly enabled.

## Run the API alone

```bash
dotnet run --project src/StarterApp.Api
```

Standalone runs fall back to the connection strings in `appsettings.Development.json` (copy the
tracked `.example` file; the real file is git-ignored). You must run migrations yourself first and
supply a PostgreSQL, Redis, and OIDC authority the API can reach. `scripts/dev/keycloak.sh` starts
(or reuses) the same dev Keycloak the AppHost runs, on `:8090` with the committed realm imported;
point `Identity:Authority` at `http://localhost:8090/realms/starterapp` with
`Identity:RequireHttpsMetadata=false`, and `scripts/dev/keycloak.sh stop` removes it. Service Bus is optional in
Development: with no `ConnectionStrings:servicebus` the publisher is a no-op. Outside
Development and Testing a missing Service Bus connection string fails start-up on purpose.

A `ConnectionStrings:database` that names a `Username` but no `Password` makes the API connect
to Azure Database for PostgreSQL as its hosting identity: `DatabaseAuthentication` fetches an
Entra token through `DefaultAzureCredential` and Npgsql presents it as the password, refreshing
it before expiry. The start-up log names the mode it chose. The migrator resolves the same token
once up front (`DatabaseAuthentication.ResolveForDirectUseAsync`) and finishes inside its lifetime.

## Migrations

Migrations run only through `StarterApp.DbMigrator`, never at API start-up. Under Aspire that
happens automatically. Standalone, the migrator reads the same `ConnectionStrings:database` key as
the API, from configuration or the command line:

```bash
dotnet run --project src/StarterApp.DbMigrator -- --ConnectionStrings:database "<administrator-connection-string>" \
  --DatabaseLogins:Api:Name starterapp_api --DatabaseLogins:Api:Password "<a-local-password>"
```

The migrator signs in as the server's administrator and owns the schema. After the scripts it grants
the application roles and creates the logins it is given (`DatabaseLogins:Api` and
`DatabaseLogins:Functions`). The API and the worker then sign in as those logins, never as the
administrator: each refuses to start on a login that is a superuser, can bypass row-level security, can
create roles, or can act as the tables' owner (`DatabaseLoginGuard`), because tenant isolation holds only
against a login that cannot switch it off. `appsettings.Development.json.example` names the API's login.

Real deployments run the migrator to completion (a job, init container, or release step) before
rolling out the new API and Functions revisions; the previous revision keeps serving against the new
schema meanwhile, which is what expand/contract migrations are for. The AppHost's
`WaitForCompletion(migrator)` holds only under Aspire: once published, the order is the deployer's. A
revision that starts first answers not-ready on `/health/readiness` (the `database-schema` check compares
the migration journal with the scripts the build embeds) until the migrator has run.

Each script runs in its own transaction, under `lock_timeout` (`Migrator:LockTimeout`, 5 seconds) and
`statement_timeout` (`Migrator:StatementTimeout`, 15 minutes), so a script that waits on live traffic's
lock fails and the run stops with the scripts before it applied; run the job again. A script whose first
line is `-- migrator: no-transaction` runs outside a transaction and holds one statement, for
`CREATE INDEX CONCURRENTLY`, and waits for locks up to `Migrator:NoTransactionLockTimeout` (10 minutes). Two runs at once are safe: each takes a PostgreSQL advisory lock before
reading `schemaversions`, so the second waits and then finds nothing pending. To add a migration, add the next numbered `.sql` file under
`src/StarterApp.DbMigrator/Scripts/` with explicit deterministic names for every constraint and
index, then run the tests; the migration conventions check embedding and naming. Details in
`.claude/skills/data-access/SKILL.md`.

## Calling the API

All `/api/v1` routes require an OIDC bearer token the API validates itself. Health and OpenAPI
endpoints are public. Mint a token from the dev Keycloak realm with the command in
[API-ENDPOINTS.md](API-ENDPOINTS.md); write routes additionally need the matching `*:write`
scope and `mfa` in the `amr` claim, which every dev user carries as an attribute except
`password-only`.

## Run the web app

```bash
cd web && npm install && npm run dev    # http://localhost:5173
```

The web app signs you in through the dev Keycloak on `:8090` (the AppHost pins it there) and calls
the API through the Vite proxy at `http://localhost:5164`, the API's own launch profile. Under the
AppHost the API's port is the one the dashboard shows: pass it as `VITE_API_URL`. The page walks
through a product, a customer and an order, and shows the token's claims and the API's refusals.
[`web/README.md`](../web/README.md) covers the generated client, the tests and the image.

## Tests

```bash
dotnet test                                                                # everything; needs Docker
dotnet test --filter "Category!=Integration"                             # unit + convention + fuzz; no container engine needed
STARTERAPP_ASPIRE_TESTS=true dotnet test tests/StarterApp.AppHost.Tests  # Aspire end-to-end
```

Aspire end-to-end tests live in `tests/StarterApp.AppHost.Tests` and boot the full distributed app
once per collection. They are `[AspireFact]`s: skipped, and reported as skipped, unless
`STARTERAPP_ASPIRE_TESTS=true` is set. Which project a new test belongs in is covered by
`.claude/skills/testing-strategy/SKILL.md`.

A test class on the shared database and web host (`ApiTestFixture` or `TestDatabaseFixture`) carries
`[Trait("Category", "Integration")]` whatever its namespace, so the fast filter leaves it out;
`TestSplitConventionTests` fails a class that uses the fixture without it.

In CI the build job builds the solution once and runs the fast tests, and a `format` job beside it runs
`dotnet format --verify-no-changes` over the whole solution, the pre-push gate's check. On a self-hosted runner it hands
its Release output to the `integration` shards and the browser job, which take it instead of compiling
again (`.github/actions/build-output`); a shard runs the test DLL with its filter. A job that finds no
output for its commit, and every job on a GitHub-hosted runner, builds for itself, and its log says
which it did. The Aspire job always builds its own test project. How a derived project tags its tests,
sizes its shards and picks its runners is in `docs/runbooks/ci-test-split.md`.

## Container images

Aspire uses the Functions Dockerfile directly; the other images exist for deployment and are
validated in CI, each built and Trivy-scanned in its own `docker-build` job. The API image also builds the web app and serves it on its own origin
(`docs/decisions/2026-12-04-the-api-serves-the-web-app.md`). To build them locally from the repo root:

```bash
docker build -f src/StarterApp.Api/Dockerfile .
docker build -f src/StarterApp.DbMigrator/Dockerfile .
docker build -f src/StarterApp.Functions/Dockerfile .
```

Production-like environments supply connection strings and the `Identity:Authority` and
`Identity:Audience` settings through the platform, or one `Identity:Issuers:<name>` entry per
issuer when the API trusts several (`docs/runbooks/two-issuers.md`). OpenAPI and Scalar are exposed only in
Development.

## Publishing to Azure

The AppHost describes the Azure shape in publish mode and nothing else in this repository does:

| Resource | Locally | Published |
|---|---|---|
| `postgres` | container (password) | Azure Database for PostgreSQL, Entra-only; each app's managed identity is the user; no public access, reached through a private endpoint |
| `vnet` | not used | a virtual network: `apps-subnet` for the Container Apps environment, `private-endpoints-subnet` for the database's private endpoint, and the `privatelink.postgres.database.azure.com` DNS zone linked to it |
| `storage`, `servicebus` | emulators (keyed connection strings) | the Azure services, endpoints + managed identity |
| `redis` | container | Azure Managed Redis (Balanced B0), Entra auth only — access keys disabled; the by-id query cache only, browser sessions are in Postgres |
| `seq` | container | not published; logs and traces reach the Aspire dashboard and Log Analytics over OTLP |
| `keycloak` | container with `Realms/` bind-mounted, `admin`/`admin` | the same image with the realm copied in (`Realms/Dockerfile`); admin password is a generated secret parameter |
| `migrator` | project, run once, before the API starts | a Container App **job** the deployer runs to success before rolling out the new `api` and `functions` revisions |
| `api`, `functions` | as today | container apps in one Container Apps environment, each with its own managed identity; `api` is public behind the operator allow-list, `functions` has internal ingress only |
| `web` | the Vite dev server | not published; the API image builds the web app and serves it on its own origin, given as the `web-origin` parameter |
| `keyvault` | not used; browser sessions are encrypted with the framework's local key ring | Azure Key Vault (RBAC) with one key, `session-key-ring`, that wraps the browser session key ring; only the API's identity may wrap and unwrap with it, and the key ring itself is a blob in the `session-key-ring` container of `storage` (`docs/runbooks/session-encryption.md`) |

Every deployed dependency is reached with the app's managed identity: there is no key, password or
connection string anywhere in the environment (Postgres has password authentication disabled, Redis has
access keys disabled, and the Key Vault holds a key, not a secret). The one exception is the Keycloak *realm*, whose well-known dev users are the point,
and whose session client secret reaches the API as a plain setting (`Identity__Session__ClientSecret`). The
published Postgres server has public network access disabled and no firewall rule: the apps reach it through a
private endpoint in the virtual network the Container Apps environment runs in, so nothing outside that network,
in Azure or not, can open a connection (`docs/decisions/2026-12-12-the-published-database-takes-no-connection-from-all-of-azure.md`).
Because that realm's users carry `amr: ["pwd","mfa"]` as a static attribute, publish mode refuses to run unless
`DEPLOY_ACK_DEV_IDP=true` acknowledges the deployment is a test environment; a derived project replaces
the `keycloak` resource with its real identity provider instead.

The `azure.yaml`, environment values and ingress restrictions belong to the hosting environment's
repository (`docs/DECISIONS.md`, "Production infrastructure as code"); deploy from there, never from here.

To see exactly what would be published, generate the publish output locally. It writes Bicep and
touches nothing in Azure:

```bash
dotnet tool restore
DEPLOY_ACK_DEV_IDP=true dotnet aspire publish --apphost dev/StarterApp.AppHost/StarterApp.AppHost.csproj \
  --output-path /tmp/starterapp-publish --non-interactive
```

It writes `main.bicep` and one folder per Azure resource and container app (the migrator's is a
`Microsoft.App/jobs` resource with `triggerType: 'Manual'`). Without the acknowledgement it stops with the
refusal above and writes nothing. Do not start publish mode with `dotnet run`: on Aspire 17 it hands the
AppHost to `aspire run`, which exits with "The AppHost is in publish mode and cannot be started with 'aspire
run'. Use 'aspire publish' instead." A hosting repository that still deploys with `azd` consumes the legacy
manifest, which Aspire keeps only for that; to read it, run `dotnet aspire do publish-manifest` with the same
`--apphost` and an `--output-path` ending in a `.json` file name. `PublishedShapeTests` in
`tests/StarterApp.AppHost.Tests` holds the published shape without containers or Azure, and
`docs/decisions/2026-12-11-publish-with-the-aspire-cli.md` records what was checked and why.

## Troubleshooting

- **API never becomes healthy.** Check the migrator resource in the dashboard first; the API waits
  for it. Then confirm PostgreSQL is healthy.
- **Service Bus emulator not ready or exit code 139.** The emulator rejects any TTL over one hour;
  run mode clamps for it. See the development-workflow skill for the reset script.
- **Tests fail with `DockerUnavailableException`.** The integration and DB-backed handler tests
  need a running Docker engine.
- **Wrong `dotnet` picked up.** If a globally installed SDK shadows the pinned one in
  `global.json`, check `dotnet --version` from the repo root.
