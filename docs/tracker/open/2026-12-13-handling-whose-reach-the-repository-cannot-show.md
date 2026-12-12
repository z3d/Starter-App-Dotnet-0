# Five pieces of handling whose reach the repository cannot show were kept by the removal-on-merit pass

- **Found:** 2026-12-13
- **Who can move it:** an agent, once each question is answered
- **Waits on:** the answer named under each item

Kept under rule 6 of `.claude/skills/removal-on-merit/SKILL.md`. Each says where the pass looked and what would settle it.

1. `session.Issuer ?? default` in `BrowserSessionMiddleware`, `BrowserSessionEndpoints` and `JwtIdentityMiddleware` reads a session stored before sessions recorded their issuer (12 December 2026). A session lives ten hours at most, so the first half is dead ten hours after a deployment takes that change; what a deployed `browser_sessions` table holds is not in the repository. The same expression also sends a session whose issuer was later removed from configuration to the default issuer, and no test covers that. Settled by: a test for the removed issuer, and the owner's word that every deployment is past the ten hours.
2. `ApplicationRoleSetup.LoginSql` still creates the Entra principal itself, though `CreateEntraPrincipalsAsync` now creates it first. Whether the inner create can be reached depends on where Azure installs the `pgaadauth` functions, which the change that added the outer create marks unconfirmed. Settled by: a run against an Entra-only Azure server.
3. `AzureBlobPayloadArchiveStore` catches `BlobNotFound` after `DeleteBlobIfExistsAsync`. The pass believes the SDK already answers false for a missing blob and did not read the package. Settled by: the SDK's source or a test against Azurite.
4. `NextAssistantTurnQuery` catches `AnthropicIOException` for a model that cannot be reached. Not confirmed that the SDK wraps a refused connection in that type. Settled by: a test with a refused connection.
5. In the web app, `pageFor` in `web/src/lib/assistant.ts` always answers nothing, so the "Open it" button in `web/src/components/assistant-home.tsx` cannot show. The assistant was brought in as a shape for derived projects to fill, and no decision file says whether this map is one of the places they fill. Settled by: the owner.

Two smaller gaps in the web app were seen and left: a failed record list in the assistant's record picker now says so but offers no retry, and a theme id the web app does not know is shown as the default theme in use.
