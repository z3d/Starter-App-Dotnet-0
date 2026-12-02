# Every outbound client shares one resilience pipeline, so a stalled or failing service refuses calls to the others

- **Found:** 2026-12-02
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-02

`ConfigureHttpClientDefaults(http => http.AddStandardResilienceHandler())` in `src/StarterApp.ServiceDefaults/Extensions.cs` builds its pipeline before any client has a name, so every client gets the pipeline named `-standard` with no instance key: one concurrency limiter (1000 permits, no queue) and one circuit breaker for all of them. The pipeline's own log lines name it (`Source: '-standard//Standard-Retry'`) for both clients.

Seen in `OutboundClientIsolationTests`, which build the services as `Program.cs` does and swap only the primary handlers and the clock:

- A thousand calls stalled at the identity provider fill the limiter, and the next call to the assistant's model is refused with `RateLimiterRejectedException` without reaching the model. The same the other way round.
- A hundred failed calls to one service open the breaker, and the next call to the other service is refused with `BrokenCircuitException`. The same the other way round.

This contradicted the 2026-11-21 decision (`docs/DECISIONS.md`, "Outbound clients are registered one per service, each with its own handler"), which said each client gets its own retry, timeout and breaker state; its replacement, `docs/decisions/2026-12-02-outbound-clients-one-per-service-with-their-tests.md`, keeps the intent and points here. 
## What was wrong

The default standard handler is added in `ConfigureHttpClientDefaults`, where a client's builder has no name, so its pipeline has no per-client key. Each outbound client is now registered through `AddOutboundHttpClient(name, options)` (`src/StarterApp.Application/Infrastructure/Upstream/OutboundHttpClientExtensions.cs`). It takes the shared default resilience handler off that client and adds a standard handler of the client's own, whose pipeline is named after the client (`identity-provider-standard`, `assistant-model-standard`), with the client's own options. The default handler stays for any other client the factory builds, and service discovery stays on every client. A pipeline per authority (`SelectPipelineByAuthority`) was tried and not kept: two clients on one host would still share.

`OutboundClientIsolationTests` now asserts the decision, both ways round and with both clients on different hosts and on the same host: a client stalled with a thousand calls is refused by its own limiter while the other answers with the fake clock unmoved, and a breaker opened by a hundred failures on one client does not refuse the other. Before the fix all eight failed: the other client was refused with `RateLimiterRejectedException` or `BrokenCircuitException`. With per-authority pipelines the four same-host cases failed; with the shared handler left in place beside each client's own, the four stalled cases failed. `OutboundClientRegistrationTests` checks that service discovery still resolves each client's addresses (it failed for both clients with `AddServiceDiscovery` taken out of the defaults), and `OutboundClientConventionTests` fails on an `AddHttpClient` outside `AddOutboundHttpClient` (it failed on the two registrations as they were).
