# Every outbound client shares one resilience pipeline, so a stalled or failing service refuses calls to the others

- **Found:** 2026-12-02
- **Who can move it:** an agent, once the owner agrees to change the outbound clients' behaviour
- **Waits on:** the owner's agreement to the fix below; it changes how every derived project's outbound calls are limited and broken

`ConfigureHttpClientDefaults(http => http.AddStandardResilienceHandler())` in `src/StarterApp.ServiceDefaults/Extensions.cs` builds its pipeline before any client has a name, so every client gets the pipeline named `-standard` with no instance key: one concurrency limiter (1000 permits, no queue) and one circuit breaker for all of them. The pipeline's own log lines name it (`Source: '-standard//Standard-Retry'`) for both clients.

Seen in `OutboundClientIsolationTests`, which build the services as `Program.cs` does and swap only the primary handlers and the clock:

- A thousand calls stalled at the identity provider fill the limiter, and the next call to the assistant's model is refused with `RateLimiterRejectedException` without reaching the model. The same the other way round.
- A hundred failed calls to one service open the breaker, and the next call to the other service is refused with `BrokenCircuitException`. The same the other way round.

This contradicts the 2026-11-21 decision (`docs/DECISIONS.md`, "Outbound clients are registered one per service, each with its own handler"), which said each client gets its own retry, timeout and breaker state; its replacement, `docs/decisions/2026-12-02-outbound-clients-one-per-service-with-their-tests.md`, keeps the intent and points here. The tests assert today's behaviour, with a comment pointing here.

A fix tried and not kept: `AddStandardResilienceHandler().SelectPipelineByAuthority()` gives each scheme, host and port its own pipeline instance. With it, all four isolation tests fail for the right reason (the other client's call reaches its service), and the other 35 outbound tests still pass. Two clients that call the same host would still share; a registration per client (`AddHttpClient(name).AddStandardResilienceHandler()` with the default removed for those names) would not, at the cost of every new client having to add it. Either changes behaviour in every derived project, so it waits on the owner. When it lands, the isolation tests assert that the other client answers, and the scripted endpoints give each service a body its client can read.

In production the effect is unconfirmed beyond the tests: the limit is a thousand concurrent calls per process and the breaker needs a hundred calls in thirty seconds with one in ten failing, so it would take an outage of one service under load to refuse calls to the other.
