# The worker's identity can write the session key ring's blob, through its account-wide storage role

- **Found:** 2026-12-12
- **Who can move it:** an agent, once the owner agrees to narrow the payload archive's roles
- **Waits on:** the owner's decision on narrowing the storage roles to containers

Published, the session key ring is a blob in its own container, `session-key-ring`, and the AppHost grants the API's identity Storage Blob Data Contributor on that container alone (`dev/StarterApp.AppHost/SessionKeyRing.cs`). That is not the only route to it: `WithReference(payloadArchive)` gives both the API's and the worker's identities Storage Blob Data Contributor on the whole storage account (`api-roles-storage` and `functions-roles-storage` in the publish output, 12 December 2026). So the worker can read and write the key ring's blob.

It cannot use a key it reads: every key is wrapped by the Key Vault key, and only the API's identity may unwrap. It could write a key of its own into the ring, and Microsoft's guidance is that "The Data Protection system intentionally doesn't provide protection against a cyberattacker who gains write access to the key repository" (https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview). A compromised worker could then plant a key the API would use.

The fix is to give each identity Storage Blob Data Contributor on the containers it uses instead of the account (the containers the payload archive writes for both, the key ring's for the API only), which changes the payload archive's role model and is not done here. Not confirmed against Azure: nothing is deployed.
