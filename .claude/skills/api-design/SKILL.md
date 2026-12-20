---
name: api-design
description: Adding or changing Minimal API endpoints — required route metadata, error mapping, pagination envelope. Use when creating or modifying API endpoints or endpoint filters.
user-invocable: false
---

# API Design

Endpoints live in `src/StarterApp.Api/Endpoints/`, one `IEndpointDefinition` per resource, auto-discovered by `MapApiEndpoints()`. Copy the shape of `CustomerEndpoints` — it is the reference implementation.

## The rules

`ApiConventionTests` enforces the first four from mapped endpoint metadata, so a violation fails the build rather than shipping an unprotected route:

- Every `/api/v1` group calls `.RequireAuthorization()` — the API validates OIDC/JWT bearer tokens itself.
- Every route declares `.RequireScope("{area}:read|write")`.
- Every non-GET route also calls `.SecuredBy2Fa()` (the validated token's `amr` claim must include `mfa`, or whatever the issuer's `MfaValues` name in its `AuthenticationMethodClaims`).
- A route or group that is for one kind of user only calls `.RequireIssuer("<issuer name>")`; another issuer's valid token gets 403, and a name that is not configured stops start-up. The sample's routes require no issuer (`docs/runbooks/two-issuers.md`). A scope that administers a whole tenant goes in `ElevatedScopes.All`: it is dropped from the token of any issuer not set to grant it (`GrantsElevatedScopes`, on only for the default issuer unless set). A route for one kind of person calls `.RequireRole(...)` (any one of the roles named admits; each call must be met); a role that admits staff goes in `StaffRoles.All`, and is dropped from the token of any issuer not set to grant it (`GrantsStaffRoles`, on only for the default issuer unless set). Each issuer names where its roles are with `RoleClaims` (`roles` unless set).
- Every handler binds a `CancellationToken` and forwards it to `mediator.SendAsync`.
- Health/liveness probes stay anonymous — orchestrator probes carry no bearer token.
- Handlers are `private static`, dispatch to the mediator, and shape the HTTP result — nothing else. A query returning `null` becomes `Results.NotFound()`.
- Declare `Produces`/`ProducesProblem` — the OpenAPI doc feeds the DAST scan, so its accuracy is load-bearing.
- **Don't catch exceptions in an endpoint to shape a status.** One closed mapping table, `WebApplicationExtensions.ResolveExceptionStatusCode` (the `StatusCodeSelector` of `UseExceptionHandler`), owns all of it; add to the table instead. Bare BCL exceptions map to 500 on purpose (`docs/DECISIONS.md`).
- **A request instant is UTC.** A `DateTimeOffset` in a body, query or route value with a non-zero offset is a 400 naming the field (`RequestInstants`, run by the mediator with the validators, so after the endpoint's scope and MFA filters; it walks the request's own types, generic containers and tuples eight levels deep), before Npgsql can refuse it as a 500. A calendar day is a `DateOnly`, never an instant.
- **Middleware for global concerns, endpoint filters for route-specific ones.** Middleware runs once per request before routing; filters run after routing and parameter binding, only for matched endpoints.
- **Pagination:** `page`/`pageSize`, `LIMIT @FetchSize OFFSET @Offset` on an order made total with the id, fetch `pageSize + 1`, trim in `PagedAsync`, return `PagedResponse<T>` (`{ data, hasMore }`). No COUNT per list call — if a frontend needs a total, add a count endpoint. Never cut a list with a fixed `LIMIT n`: it drops the rest unseen. A list bounded by what it reads (one order's lines, a date range) is named in `PagingConventionTests` with its bound, which enforces all of this.

## Depth

| Topic | Reference |
|---|---|
| Full endpoint example, auto-discovery mechanism, filter example, Problem Details setup | [reference/endpoint-patterns.md](reference/endpoint-patterns.md) |

## Related skills

- `cqrs-patterns` — the handlers behind the routes
- `testing-strategy` — integration tests for the endpoint surface
