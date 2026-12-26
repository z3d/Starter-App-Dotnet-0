# A settings file or a user secret could acknowledge the dev identity provider

- **Found:** 2026-12-26
- **Who can move it:** nobody; fixed
- **Waits on:** nothing
- **Done:** 2026-12-26

Found in a derived product's review.

## What was wrong

Publishing refuses unless `DEPLOY_ACK_DEV_IDP` is `true`, because the published Keycloak carries the dev realms. The AppHost read it from all of its configuration, so a line left in a settings file or a user secret acknowledged every later publish in silence. It now reads only the environment variable or the argument `--DEPLOY_ACK_DEV_IDP=true`, and the argument wins.

Three cases of `Publishing_AcknowledgedOnlyThroughConfiguration_IsRefused` failed before and pass now. A settings file and a user secret themselves were not tried; the cases go through the same configuration.
