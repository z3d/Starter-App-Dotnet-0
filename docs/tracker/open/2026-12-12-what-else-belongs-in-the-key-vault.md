# The published stack now has a Key Vault, holding only the session key ring's key; what else goes in it is the owner's

- **Found:** 2026-12-12
- **Who can move it:** the owner, then an agent
- **Waits on:** the owner's decision on which secrets move into the vault

Publishing now adds a Key Vault (`keyvault`) for one key, `session-key-ring`, which wraps the browser session key ring (`docs/decisions/2026-12-12-browser-session-tokens-are-encrypted-at-rest.md`). Nothing else was moved into it, on purpose. What could go there, for the owner to decide:

- **The browser session's client secret.** Today a plain environment variable on the API (`Identity__Session__ClientSecret`), and when `Identity:Session:ClientSecret` is not set the AppHost passes a fixed development value even when publishing. As a vault secret it would reach the API as a Key Vault reference, and the API's identity would need Key Vault Secrets User on that one secret.
- **Keycloak's generated admin password.** Today a Container App secret, kept in the deployer's state.
- **A derived product's own secrets**: an identity provider's client secret, a partner's API key, the assistant's model key (`Assistant:ApiKey`).

Also open on the vault itself, not decided here: purge protection (off; Azure's soft delete is on by default), network access (public endpoint, RBAC only), and a rotation policy for the key (none; Data Protection takes a versionless key identifier, so the key can be rotated, but old versions must be kept).
