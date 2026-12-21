# A published-shape test set the dev identity provider's acknowledgement for the whole process

- **Found:** 2026-12-21
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-21

A CI diagnosis in derived products found it; the owner approved the fix in the template on 21 December 2026. `PublishedShapeTests` built the AppHost in publish mode after setting `DEPLOY_ACK_DEV_IDP` with `Environment.SetEnvironmentVariable`, under a lock only that class took. Any other test class that builds the AppHost in publish mode at the same time read whatever value it found: a test that expects the refusal without the acknowledgement passed or failed by timing. Two products had worked round it by putting the classes in one xUnit collection, which serialises them but keeps the shared state.

## What was wrong

The AppHost read the acknowledgement only from the process environment, so a test could pass it no other way. It now reads `builder.Configuration["DEPLOY_ACK_DEV_IDP"]`, which the builder fills from the environment variable as before (`DEPLOY_ACK_DEV_IDP=true dotnet aspire publish` and CI's publish step are unchanged) and from a command-line argument. `PublishedShapeTests` passes `--DEPLOY_ACK_DEV_IDP=<value>` to each builder, empty when it means "not acknowledged", so a value in the process environment cannot stand in for it; the lock and the environment writes are gone. `Publishing_WithoutTheDevIdentityProviderAcknowledgement_IsRefused` and `Publishing_WithAnAcknowledgementOtherThanTrue_IsRefused` still hold the refusal, and every `Published_` test that the acknowledgement admits the build.

A derived product with its own publish-mode test classes passes the acknowledgement as the same argument and drops any `SetEnvironmentVariable("DEPLOY_ACK_DEV_IDP", ...)`; once none is left, a collection that existed only to serialise them can go.
