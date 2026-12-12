# Keep or delete: examples from this repository

Each example gives the three answers from the skill: whether the case can be reached, what happens when it is hit with the handling gone, and whether the handling hides the main path or masks a failure.

## 1. A rare race is kept

`CreateOrderCommandHandler` in `src/StarterApp.Application/Commands/CreateOrderCommand.cs` catches the unique-constraint violation on `IdempotencyRecordConfiguration.PrimaryKeyName` and answers with the order the other request created.

- Reached: yes. A client that times out sends the same idempotency key again while the first request is still running. It is rare, and it will happen.
- With the handling gone: the second request answers 500 to a client that did exactly what the API asked of it, and the client cannot tell whether the order exists.
- Hides or masks: no. The catch names one constraint and rethrows when it finds no order for the key.

Keep it. This is the 1% case that is a requirement.

## 2. A catch that looks like a swallow is kept, and a real swallow was removed

Keep: `ConnectionStringDescriptor` in `src/StarterApp.ServiceDefaults/ConnectionStringDescriptor.cs` catches every exception from parsing a connection string and returns a fixed placeholder.

- Reached: yes, by any mistyped setting.
- With the handling gone: the code that describes a connection for a log line throws, or a later edit logs the raw value, which is the moment a password sits in an unexpected place.
- Hides or masks: no. The function only describes the value. Opening the connection still fails loudly with the real error.

Delete: `signOut` in `web/src/lib/auth.ts` once went to the signed-out page whatever the API answered (commit 6b4ca84, `docs/tracker/done/2026-12-01-sign-out-claims-success-when-it-failed.md`).

- Reached: yes. A logout refused with 403 left the cookie and the session live.
- Hides or masks: yes. The page said the person was signed out when they were not.

The quiet path was removed. A failed sign-out now says the person is still signed in and offers the sign-out again. The difference between the two is not the width of the catch. It is whether the person is still told the truth.

Keep: `CachingBehavior` in `src/StarterApp.Application/Infrastructure/Caching/CachingBehavior.cs` serves the cached value when an early refresh fails. It is a quiet recovery and it stays, because the value has not expired, so the caller gets the same true answer every other caller gets in that window, and the failure is logged. It is also a recorded decision, found by searching `docs/DECISIONS.md` for "refresh-ahead". Once the value has expired the same failure is thrown.

## 3. Retries are judged one call at a time

Keep: `MessageSettlement` in `src/StarterApp.Functions/Infrastructure/MessageSettlement.cs` retries a failed handler up to `MaxRetries` and dead-letters a message that `IsNonRetryable` says cannot succeed.

- Reached: yes. A database blip or a malformed message arrives sooner or later.
- With the handling gone: a transient fault uses up the delivery count, and a message that can never succeed is redelivered until the broker gives up, with no reason recorded.
- Hides or masks: no. Every outcome is logged and the dead-letter carries the failure type.

Delete: the identity provider's HTTP client once ran the library's default retries, which retry a POST like a GET (commit 462a99d). A token call spends a grant, so a refresh the provider answered with 503 was posted four times. The retry was removed for that client with `Retry.DisableForUnsafeHttpMethods()` in `src/StarterApp.Application/Infrastructure/ServiceCollectionExtensions.cs`.

```text
Removed: the default retry on the identity provider's token calls
Scenario: the provider answers 503 or times out during a code exchange or a refresh
Behaviour now: the call is posted once; the failure arrives as an upstream failure and the session stays signed in on its current token
Evidence: every call on that client is a POST that spends a grant; BrowserSessionTests covers the refused and the failed refresh
```

Retries are not good or bad as a class. The same three questions kept one and removed the other.

## 4. A case that was reachable and not handled is added

The catches around the token refresh in `BrowserSessionMiddleware` named two exception types. The resilience handler's timeout and open-circuit failures are neither, so a request during a provider outage answered 500 (commit cb88430, `docs/tracker/done/2026-12-01-identity-provider-failure-becomes-500.md`). The fix widened the catch through `IdentityProviderClient.Failed` and added tests for each failure.

This is rule 7. An outage of a dependency is rare and certain, so new code handles and tests it. Leaving it out is not YAGNI.

## 5. A speculative seam: kept in the template, deleted in a derived project

`IFeatureToggles` in `src/StarterApp.Application/Infrastructure/FeatureToggles/IFeatureToggles.cs` has one implementation.

- In the template it stays. Its reader exists today: the derived project that copies the shape (`.claude/rules/backend.md`).
- In a derived project it is removed at the first module unless a module uses it, with a re-add trigger (`docs/DERIVATION-PRUNING.md`, held by `DerivationConventionTests`). "A module might want it later" is a need with no caller.

The same code gets two answers because the callers differ, not because the authors do.

## 6. Reachability that the repository cannot show

A branch that reads a row shape, a setting or a message format written by an earlier version may look dead in the code, because no current code writes that shape. Whether a deployed database or queue still holds one is not something the repository can answer. Keep the branch, and record the question in `docs/tracker/open/` with the query that would settle it. A migration script is the standing case: it is read as if its tables already had rows (`.claude/rules/backend.md`).
