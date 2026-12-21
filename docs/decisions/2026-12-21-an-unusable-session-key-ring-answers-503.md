# A session key ring that cannot be used answers 503 with Retry-After

- **Date:** 2026-12-21
- **Decided by:** delegated to the agent that fixed it, on the owner's approval of the fix on 21 December 2026
- **Status:** Accepted

When the session key ring cannot be used during a request (its Key Vault key cannot unwrap the ring, or the ring cannot be loaded to protect a new entry), `BrowserSessionStore` throws `BrowserSessionKeyRingUnavailableException` and the API answers **503 Service Unavailable**, `application/problem+json`, with `Retry-After: 30` and the detail "Your session cannot be read or saved just now. Try again shortly." The store logs one Error, "The session key ring could not be used for a browser {EntryKind} entry; the entry is kept and the request answers 503", with the exception. Neither the response nor the log line carries a token, a cookie, the client secret or the entry: the exception is Data Protection's, which names a key id at most, and its inner one is the vault client's.

Before, the store rethrew Data Protection's `CryptographicException`, which `ResolveExceptionStatusCode` sends to the 500 default, so every request with a session cookie answered 500 while the vault was out.

Why 503 and not another answer:

- **Not 500.** Nothing in the API is wrong; a dependency is out, and alerting reads a 500 as a bug.
- **Not 401, or no session.** The entry is still good, and treating it as no session would sign out everyone the replica serves for the length of a vault outage. The 12 December decision (`2026-12-12-browser-session-tokens-are-encrypted-at-rest.md`) keeps the entry and the cookie for exactly that reason; this keeps it, and only changes the status the failed request gets.
- **Not 502.** The API is not a gateway relaying the vault's answer; the request cannot be served until a dependency returns, which is what 503 says, and what the API already answers when the identity provider cannot be reached to check a token (`IdentityProviderOutage`, also `Retry-After: 30`). The web client treats both the same.

The start-up guard is unchanged: outside Development and Testing, with sessions on, the API still refuses to start without `Identity:Session:KeyRing:BlobUri` and `Identity:Session:KeyRing:KeyVaultKeyUri`. This decision covers only a vault or blob that is configured and does not answer mid-request.

**Re-add trigger:** a deployment where the key ring is local to the replica (no vault), where an unusable ring is a fault of the replica and not a dependency's outage; or a web client that must tell a key ring outage from an identity provider outage.
