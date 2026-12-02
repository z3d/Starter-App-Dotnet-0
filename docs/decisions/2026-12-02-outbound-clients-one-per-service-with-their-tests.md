# Outbound clients are registered one per service, and tests hold each client to it

- **Date:** 2026-12-02
- **Decided by:** the owner (the isolation test the 2026-11-21 decision called for, asked for on 2 December 2026)
- **Status:** Accepted
- **Replaces:** docs/DECISIONS.md "Outbound clients are registered one per service, each with its own handler"

The starter now calls two outside services, so the earlier decision's trigger for an isolation test has been met: the identity provider's token endpoint (`IdentityProviderClient`, client `identity-provider`, registered by `AddJwtIdentity` in the API only) and the assistant's model (`ClaudeAssistantModel`, client `assistant-model`, registered by `AddApplication` in the API and the worker). Each outside service gets its own named `HttpClient`, declared as a `HttpClientName` constant and registered through `AddOutboundHttpClient(name, options)` (`src/StarterApp.Application/Infrastructure/Upstream/OutboundHttpClientExtensions.cs`). That takes the default resilience handler, which `ConfigureHttpClientDefaults` in ServiceDefaults adds to every client, off the client and gives it a standard handler of its own, whose pipeline is named after the client and takes the client's own options. Service discovery and the rest of the defaults still apply to it. A pipeline keyed by authority (`SelectPipelineByAuthority`) was the alternative: it would still let two clients on one host share. The earlier decision's rule that a client throws `UpstreamServiceException` once its retries are spent does not yet hold for the pipeline's own rejections (`docs/tracker/open/2026-12-02-outbound-posts-retried-and-model-turns-cut-at-ten-seconds.md`).

A defect found by the first isolation test, every client sharing the one default pipeline, was fixed by this registration (`docs/tracker/done/2026-12-02-outbound-clients-share-one-resilience-pipeline.md`).

The tests, all in `tests/StarterApp.Tests`:

- **`OutboundClientIsolationTests`** stalls one client with enough calls to fill its concurrency limit, and fails one with enough calls to open its breaker, both ways round and with the two clients on different hosts and on one host, and asserts that the other client still answers before any timeout could pass.
- **`OutboundClientRegistrationTests`** asserts that service discovery still resolves each client's addresses.
- **`OutboundClientResilienceTests`** covers, for each client, which failures are retried (408, 429, 5xx, a connection failure, an attempt timeout) and which are not (other 4xx, the caller's own cancellation), four attempts, the ten-second attempt timeout and thirty-second total, and a 429's `Retry-After` honoured to the tick. It also pins what the two services do on top: a token refresh is posted up to four times, and a model turn up to twelve (the model SDK's own two retries around the pipeline's four attempts). Retrying these POSTs, and cutting a model turn at ten seconds, is recorded in `docs/tracker/open/2026-12-02-outbound-posts-retried-and-model-turns-cut-at-ten-seconds.md`.
- **`OutboundClientConventionTests`** fails on an `AddHttpClient` anywhere but inside `AddOutboundHttpClient`, when `AddOutboundHttpClient` or `CreateClient` does not name its client by a `HttpClientName` constant, when two constants hold the same name, or when a declared client has no entry in `OutboundHost.Clients`, the list both test classes run every case over.

The tests build the services with the calls `Program.cs` makes (`AddServiceDefaults`, `AddApplication`, `AddJwtIdentity`) and swap only each client's primary handler and the clock: the pipelines run on a fake `TimeProvider`, so no test waits on a real timeout.

**Re-add trigger:** None for the tests; a client added without its case fails `OutboundClientConventionTests`. Revisit the per-client defaults when a client must not be retried, or needs a longer timeout than the standard handler's: it says so in its own options, and its case in `OutboundClientResilienceTests` asserts them.
