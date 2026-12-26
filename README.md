# Starter App Project with .NET Aspire

A production-grade template for a .NET 10 service: a layered monolith with CQRS and DDD over PostgreSQL, orchestrated locally by .NET Aspire, with domain events published through a transactional outbox to Azure Service Bus and consumed by Azure Functions, and a React web app that signs in with OIDC and calls the API through a generated client. Licensed under the MIT License; see [LICENSE](LICENSE).

It is maintained by AI agents, so it favours mechanical rules over architectural taste. The convention tests under `tests/StarterApp.Tests/Conventions/` are the authority on structure; [AGENTS.md](AGENTS.md) holds the rules they cannot enforce; [docs/decisions/](docs/decisions/) records why each notable choice was made and what would justify revisiting it, one file per decision, with those from before 2026-12-01 in the frozen [docs/DECISIONS.md](docs/DECISIONS.md). A project derived from this template prunes the sample domain and every capability its first module does not use ([docs/DERIVATION-PRUNING.md](docs/DERIVATION-PRUNING.md)).

If the template saves you time, you can [sponsor its upkeep](https://github.com/sponsors/z3d). A derived project drops this line.

## Run it

Prerequisites: the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), the Aspire CLI at the version of the `Aspire.Hosting` packages (pinned in `.config/dotnet-tools.json`; `dotnet tool restore` installs it, and the AppHost's first build fetches the same version from nuget.org through `dnx` and unpacks its dashboard and orchestrator into `~/.aspire`), a running Docker-compatible container engine ([Docker Desktop](https://www.docker.com/products/docker-desktop) or [Podman](https://podman.io/); Aspire-managed dependencies, the Functions runtime container, Testcontainers and image builds all talk to its socket, and only `tests/k6/run-perf.sh` needs the `docker` CLI itself), and Node 26 with npm for the web app. With Podman, `podman machine start` fixes a `DockerUnavailable` test failure when `/var/run/docker.sock` exists. Where it does not, as when Podman was installed without administrator rights and its helper never linked it, Testcontainers needs the machine's own socket, and the socket's path inside the VM for its Ryuk container:

```bash
export DOCKER_HOST="unix://$(podman machine inspect --format '{{.ConnectionInfo.PodmanSocket.Path}}')"
export TESTCONTAINERS_DOCKER_SOCKET_OVERRIDE="$(podman info --format '{{.Host.RemoteSocket.Path}}' | sed 's|^unix://||')"
```

With only `DOCKER_HOST` set, every test fails creating Ryuk, and the containers it would have removed are left running. The pre-push hook (`.githooks/pre-push`) and Claude Code's pre-commit hook (`.claude/hooks/pre-commit.sh`) set both themselves through `.githooks/podman-socket-env`, so the exports are needed only for a `dotnet test` run by hand.

```bash
dotnet tool restore                                # the pinned Aspire CLI (and Stryker)
dotnet run --project dev/StarterApp.AppHost        # the full stack; the dashboard opens at https://localhost:17113
cd web && npm install && npm run dev               # the web app alone at http://localhost:5173 (the AppHost starts it too)
dotnet test                                        # everything; integration and Aspire tests need the container engine
dotnet test --filter "Category!=Integration"             # unit, convention and fuzz tests only; no container engine
```

The AppHost boots a dev Keycloak with the committed `starterapp` realm and points the API's `Identity:Authority` at it, so local development exercises the exact production path: OIDC discovery, a JWKS fetch and RS256 verification inside the API. There is no unsigned or bypass mode in any environment. The web app signs you in with the authorization code flow and PKCE, shows the claims the API will verify, then drives product, customer and order through the generated client. Sign in again without `orders:write` to watch the API refuse the order from the token's scopes alone, or as `password-only` to watch a write answer the step-up challenge and send you back for the second factor. The dev users and the `starterapp-dev` client are committed, well-known credentials under `dev/StarterApp.AppHost/Realms/`.

The sample domain is owner-scoped end to end: products, customers and orders belong to the tenant and subject that created them, every read filters by that owner and every write checks it, so there is no shared catalogue. That is deliberate; the sample exists to demonstrate owner scoping, not to model a store.

[docs/GETTING-STARTED.md](docs/GETTING-STARTED.md) covers running the API alone, migrations, minting a dev token, the image builds and publishing to Azure. [web/README.md](web/README.md) covers the web workspace.

## Where the rules live

| Question | Source of truth |
|---|---|
| Is this structure allowed? | `tests/StarterApp.Tests/Conventions/`, one test file per concern |
| What can the compiler and the tests not catch? | [AGENTS.md](AGENTS.md), with the traps that cost a session, and the rules for each area under `.claude/rules/` (backend, web, the recorded decisions' re-add triggers) |
| Why was it done this way? | [docs/decisions/](docs/decisions/), one file per decision; decisions before 2026-12-01 in [docs/DECISIONS.md](docs/DECISIONS.md), which is frozen |
| How do I write a handler, an entity, an endpoint, a test? | `.claude/skills/`, with pinned exemplars under `docs/exemplars/` |
| What is still open? | [docs/tracker/open/](docs/tracker/open/), one file per piece of open work or defect; entries before 2026-12-01 in [docs/ARCHITECTURE_REVIEW.md](docs/ARCHITECTURE_REVIEW.md), which is frozen, with dated records under `docs/reviews/` |

## What it demonstrates

**Identity.** Zero-trust OIDC/JWT: the API validates every bearer token itself against the configured authority, with cached discovery and JWKS and no introspection calls. Route metadata enforces identity, scope and MFA step-up (RFC 9470) before dispatch; owner scoping is checked in query predicates and command handlers. Rate limiting is partitioned by the verified tenant and subject. The web app is the client half of that seam, and the browser holds no token: the API signs the person in (a confidential client with PKCE), keeps the tokens and gives the browser an `HttpOnly` session cookie with a CSRF token for changes, and turns the session into the bearer token its own checks validate. A generated OpenAPI client that CI fails when it is stale, and the built site served by the API on its own origin, with no web server or proxy of its own.

**Data.** EF Core for commands, Dapper for queries, `xmin` concurrency tokens, Redis caching of by-id queries only (a cached list page would be visibly stale). Migrations run only through `StarterApp.DbMigrator`, never at API start-up, and from script 0010 each is an Expand or a Contract so the previous build keeps serving through a rollout. A connection string with no password means the hosting identity's Entra token, everywhere; a raw `new NpgsqlConnection` is a build error. Order creation takes an `Idempotency-Key`. Nothing reads the clock except through `TimeProvider`.

**Eventing.** Domain events are the wire contract: raised inside aggregates, captured into the outbox in the same save, published to Azure Service Bus by a background processor and consumed by Azure Functions through topic subscriptions, each delivery processed once through a database inbox. The migrator's `replay-outbox` verb and [docs/runbooks/event-replay.md](docs/runbooks/event-replay.md) handle a stuck or dead-lettered event. A job watch judges every timer-triggered function against its own schedule and logs what needs attention ([docs/runbooks/scheduled-jobs.md](docs/runbooks/scheduled-jobs.md)). The Service Bus emulator runs locally under Aspire.

**Payload archive and audit.** Bounded HTTP payload capture and full Service Bus payload archiving to Blob storage, as the first middleware so rejected traffic is still seen, with an explicit fail-open or fail-closed policy per channel and an entity index for breach scoping.

**Operations.** Liveness and readiness probes plus durable dependency checks for the database, cache, Service Bus and archive store; distributed tracing, metrics and structured logging through Aspire's service defaults; feature toggles that fail closed; a smoke test for a live deployment; read-only support SQL under `scripts/reporting/`; recurring async-failure patterns under `docs/investigations/`.

**Security and supply chain.** Chiseled, digest-pinned, non-root container images for the API (which serves the web app), the migrator and Functions, each built and Trivy-scanned in its own CI job and published to GHCR after a green run; CodeQL; full-history secret scanning with a pinned gitleaks; an OWASP ZAP DAST run with a cross-owner IDOR probe; a nightly k6 gate against a seeded volume; locked-mode restore with central package versions, a restricted feed and a pinned SDK; pinned GitHub Actions. When published, every dependency is reached with a managed identity and nothing is given a key.

**Testing.** Unit, convention, property-based (FsCheck), fuzz and Testcontainers integration tests in one project; Aspire end-to-end tests opted into with `STARTERAPP_ASPIRE_TESTS=true`; Vitest for the web helpers and Playwright against a stack `web/e2e/run-e2e.sh` boots itself.

## Project structure

```
starterapp/
├── src/                             # Only what ships
│   ├── StarterApp.Api/              # The web host: Program.cs and the Minimal API endpoints
│   ├── StarterApp.Application/      # What the API and the worker both run: handlers, mediator, EF and Dapper, outbox, identity, payload capture
│   ├── StarterApp.SharedKernel/     # AggregateRoot, IDomainEvent, domain exceptions, Email and Money
│   ├── StarterApp.Domain/           # The Customer/Product/Order sample: aggregates and domain events
│   ├── StarterApp.Functions/        # Service Bus subscribers (calling the application in process), archive cleanup, job watch
│   ├── StarterApp.DbMigrator/       # DbUp migrations and the replay-outbox verb
│   └── StarterApp.ServiceDefaults/  # Shared Aspire wiring, database authentication, job-run recording
├── dev/
│   └── StarterApp.AppHost/          # .NET Aspire orchestration, the dev Keycloak realm, the Azure publish shape
├── web/                             # The web app (Vite, React), its generated API client and the browser tests (npm)
├── tests/
│   ├── StarterApp.Tests/            # Unit, convention, integration, property and fuzz tests
│   ├── StarterApp.AppHost.Tests/    # Aspire end-to-end tests
│   ├── k6/                          # Performance gate
│   └── mutation/                    # Mutation testing with Stryker, on a schedule and by hand
├── dast/                            # OWASP ZAP scan and its seed
├── docs/                            # Getting started, API reference, decisions, the tracker, derivation pruning, runbooks, investigations, exemplars, review records
├── scripts/                         # Smoke test, dev scripts, reporting SQL
└── .claude/                         # Skills, path-scoped rules, reviewer agents, hooks and the review workflow for the agents that maintain this repository
```

## Deriving a project from this template

Derive with the derivation skill ([.claude/skills/derivation/SKILL.md](.claude/skills/derivation/SKILL.md)): it gives the order of work (copy, rename, record the template commit, the four decisions only a person can make, the first module, then pruning) and the test that holds each step. The pruning itself is in [docs/DERIVATION-PRUNING.md](docs/DERIVATION-PRUNING.md): at its first module a derived project removes the sample domain and every capability no module uses, and `DerivationConventionTests` fails while any of it remains. Every seam that survives there is a real boundary with a module consumer.

## Working on it

Every change is formatted, built and tested before it is committed, and every agent commit carries `Harness:` and `Model:` trailers, enforced by `.githooks/commit-msg`. Several agents may share one checkout, so work happens in a worktree that ends merged or abandoned; the hooks under `.claude/hooks/` say when one is parked. A clone should know what these do to it: `dotnet build` sets `core.hooksPath` to `.githooks`, the pre-push hook then runs the whole gate (format, build, every test project, the web checks) before any push, and at the start of an agent session `worktree-cleanup.sh` removes worktrees and local branches already merged into `origin/main` with nothing uncommitted. [AGENTS.md](AGENTS.md) has the commands and the rules.

CI checks formatting in a `format` job beside the build, and builds once: on a self-hosted runner the build job hands its Release output to the integration shards and the browser tests, which do not compile again; on a GitHub-hosted runner each job builds for itself ([docs/runbooks/ci-test-split.md](docs/runbooks/ci-test-split.md)). CI runs locally with [act](https://github.com/nektos/act): plain `act` uses the flags in `.actrc`; run a targeted job when the local engine cannot carry the whole workflow.

## Documentation

- **[Getting started](docs/GETTING-STARTED.md)**: prerequisites, running the stack, migrations, tests, image builds and publishing to Azure
- **[API endpoints](docs/API-ENDPOINTS.md)**: every Minimal API endpoint with examples and how to mint a dev token
- **[Rules of the codebase](AGENTS.md)**: what agents and people must follow, and where each subsystem is documented
- **[Recorded decisions](docs/decisions/)**: why each notable choice was made and what would justify revisiting it, one file per decision; those from before 2026-12-01 are in the frozen [docs/DECISIONS.md](docs/DECISIONS.md)
- **[Derivation pruning](docs/DERIVATION-PRUNING.md)**: turning this template into a project
- **[The tracker](docs/tracker/)**: open work and defects found in `open/`, closed ones in `done/`; entries from before 2026-12-01 are in the frozen [docs/ARCHITECTURE_REVIEW.md](docs/ARCHITECTURE_REVIEW.md), with dated review records under `docs/reviews/`
- **[Runbooks](docs/runbooks/)**: replaying an event, a scheduled job that failed or did not run, a deployment that changes who the database trusts, and what a derived project does when it takes the CI test split, the in-process worker, xUnit v3, the two-issuer identity, session encryption, or the tax number masks and changes that are done once
- **[The web app](web/README.md)**: the workspace, the generated client and the browser tests; deployed, the API serves it
