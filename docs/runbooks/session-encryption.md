# Taking session encryption into a derived project

Browser session entries (the tokens, and the PKCE verifier of a sign-in in progress) are encrypted before they reach the session store, with ASP.NET Core Data Protection, and deployed the key ring is kept in Blob Storage and wrapped by a Key Vault key. Why, and the numbers: `docs/decisions/2026-12-12-browser-session-tokens-are-encrypted-at-rest.md`. This page is what a derived project does when it takes the change by merge.

## What the merge brings

- `BrowserSessionStore` protects and unprotects every value; its constructor now takes an `IDataProtectionProvider`, an `IKeyManager` and a logger. A project that builds the store by hand in its own tests gives it a key ring: `TestKeyRing` in `tests/StarterApp.Tests/Infrastructure/Identity/TestKeyRing.cs` is the shape.
- `BrowserSessionKeyRing.AddBrowserSessionKeyRing` registers Data Protection with the application name and, when configured, the blob and the vault key. `AddJwtIdentity` calls it; nothing else needs to.
- Two settings, `Identity:Session:KeyRing:BlobUri` and `Identity:Session:KeyRing:KeyVaultKeyUri`, and a start-up guard that refuses to start without them outside Development and Testing when sessions are on.
- In the AppHost, published only: the `keyvault` resource with the `session-key-ring` key, the `session-key-ring` blob container, the two role assignments and the two settings on the API (`dev/StarterApp.AppHost/SessionKeyRing.cs`, `dev/StarterApp.AppHost/KeyVaultKey.cs`).

Rename `starterapp` in `BrowserSessionKeyRing.ApplicationName` with the rest of the template's names. Changing it later makes every live session unreadable once, like a lost key ring.

## The settings to provide

| Setting | Value | Where it comes from on Azure |
|---|---|---|
| `Identity:Session:KeyRing:BlobUri` | the https address of one blob, such as `https://<account>.blob.core.windows.net/session-key-ring/keys.xml`; no SAS, no query string | the storage account's blob endpoint, the container, `keys.xml`; the framework creates the blob |
| `Identity:Session:KeyRing:KeyVaultKeyUri` | the key's identifier without a version, such as `https://<vault>.vault.azure.net/keys/session-key-ring` | the key's `keyUri` (the AppHost passes the vault module's `sessionKeyRingKeyUri` output) |

As environment variables: `Identity__Session__KeyRing__BlobUri` and `Identity__Session__KeyRing__KeyVaultKeyUri`. Development and Testing need neither; with neither the framework's local key ring is used.

## The Azure resources and roles

- **A blob container of its own** in the storage account, holding only the key ring.
- **A Key Vault key**: RSA, wrap and unwrap only, in a vault with RBAC authorisation. Never delete an old version of it; keys in the ring name the version that wrapped them.
- **The API's managed identity** with Storage Blob Data Contributor on that container, and Key Vault Crypto Service Encryption User on that key. No other identity needs either; the worker never reads sessions. The API finds its identity through `AZURE_CLIENT_ID`, which Aspire sets for a user-assigned identity.

The worker and the API both also hold Storage Blob Data Contributor on the whole account through the payload archive, which reaches the key ring's container too: `docs/tracker/open/2026-12-12-the-worker-can-write-the-session-key-ring.md`.

## How to tell it is working

- **The API starts.** Deployed without either setting it stops at start-up with "Identity:Session:KeyRing:BlobUri is required outside Development or Testing when Identity:Session:ClientId is set: ..." (or the same for `KeyVaultKeyUri`). On the issuer list the sentence ends "when an issuer has a Session:ClientId", and it fires when any issuer under `Identity:Issuers` has one.
- **The blob exists** after the first sign-in: `keys.xml` in the container, holding one `<key>` that names the vault key and carries Microsoft's comment "This key is encrypted with Azure Key Vault.", with no `<masterKey>` element (that element is the key in clear, as in a local key ring).
- **The table holds no token.** Read a row (`SELECT value FROM browser_sessions LIMIT 1` as an administrator): the value starts with the bytes `09 F0 C9 F0` and contains no `eyJ` (the start of every JWT).
- **No warning in the logs** saying "A browser session entry could not be read", beyond the first hour after this change is deployed (see below).
- **A second replica, or a restart, keeps sessions.** Sign in, restart the API, call `/api/auth/session`: still signed in.

## What happens to live sessions

- **The first deployment with this change**: every entry written before it is plain JSON, which reads as no session. Each is removed when next read and its person signs in once. A browser that moves back to an old revision during a rolling rollout is signed out again.
- **The key ring is lost** (the blob deleted, the key deleted or disabled, a role removed): every live session reads as no session and everyone signs in again. Sessions are the only thing under these keys, so nothing else is lost.
- **The vault cannot be reached while a replica loads the ring**: requests that carry a session cookie fail on that replica, and sign-ins fail, until it answers, each with a 503, `Retry-After: 30` and an Error saying "The session key ring could not be used" (`docs/decisions/2026-12-21-an-unusable-session-key-ring-answers-503.md`); the entries and the cookies are kept, so nobody is signed out by it.

## A project not on Azure

Data Protection has two extension points, and a project gives the key ring both, in `BrowserSessionKeyRing.AddBrowserSessionKeyRing` in place of the Azure calls:

- **Where the ring is kept**: an `IXmlRepository` (`KeyManagementOptions.XmlRepository`), shared by every replica and persistent. In the box: `PersistKeysToFileSystem` on a shared volume, `PersistKeysToStackExchangeRedis` on a Redis with persistence, `PersistKeysToDbContext`.
- **What encrypts it at rest**: an `IXmlEncryptor` (`KeyManagementOptions.XmlEncryptor`), whose key the application can use but not export. In the box: `ProtectKeysWithCertificate`, or on Windows DPAPI; another provider's key management service through a custom `IXmlEncryptor` and `IXmlDecryptor`.

Then change the start-up guard's two checks to the project's own settings, so the API still refuses to start without a shared, protected key ring. Microsoft's pages: https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/implementation/key-storage-providers and https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/implementation/key-encryption-at-rest.
