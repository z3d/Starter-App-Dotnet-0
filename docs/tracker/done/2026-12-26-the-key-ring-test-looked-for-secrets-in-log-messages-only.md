# The key ring test looked for leaked secrets in log messages only, not in the logged exception

- **Found:** 2026-12-26
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-26

Found in a derived product's review of `BrowserSessionTests`. The test here was the same.

## What was wrong

The test, not the product. `WhileTheKeyRingsVaultCannotBeReached_ARequestWithASession_Answers503WithRetryAfter_AndTheSessionIsKept` checks that the access token, the session cookie and the client secret are in neither the response nor the log. Its log capture kept each entry's formatted message and dropped the exception logged with it, which a sink writes in full. The capture now keeps each logged exception's whole text, inner exceptions included, and the test looks there too and holds that at least one exception was logged.

It passes: no secret is there. Shown able to fail: with the stand-in vault's exception message made to carry the client secret, the old assertions passed and the new one failed; the change to the stand-in was then taken out.
