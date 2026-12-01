# A slow or failing identity provider can turn a request into a 500 where the code means to carry on

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing

Seen in `src/StarterApp.Application/Infrastructure/Identity/Session/BrowserSessionMiddleware.cs` lines 111 and 134, and `BrowserSessionEndpoints.cs` lines 147 and 205. Each catch lists `IdentityProviderRefusedException` (where it applies), `HttpRequestException` and `InvalidOperationException` only.

The provider's HTTP client takes the standard resilience handler from the service defaults, whose timeout and open-circuit failures are not among those types. A 200 answer with a malformed body throws a JSON or missing-property exception from `RequestTokensAsync`, which is not caught either. During a provider outage, a request in the refresh window would then fail with 500, although the log message beside the catch says the current token is used while it lasts.

The catch lists are confirmed by reading the code. Which exception types the resilience handler raises here is unconfirmed, and nothing was reproduced.

A likely fix: at those four places, catch everything except a cancellation of the request itself.
