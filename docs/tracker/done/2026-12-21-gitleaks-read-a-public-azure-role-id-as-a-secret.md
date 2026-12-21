# gitleaks read the public Azure role ID of Key Vault Secrets User as a secret

- **Found:** 2026-12-21
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-21

A CI diagnosis in derived products found it; the owner approved the fix in the template on 21 December 2026. Products that give an identity read access to a vault secret name the built-in role Key Vault Secrets User by its role definition ID, `4633458b-17de-408a-b874-0445c86b69e6`, in the AppHost and in the test that holds the published shape. gitleaks' generic-api-key rule reads the GUID beside a word like "secret" as a key, and the secret-scan job fails. The template does not use the role yet; the ID is in neither its tree nor its history.

## What was wrong

The ID is public: Microsoft publishes it in the list of Azure built-in roles (https://learn.microsoft.com/azure/role-based-access-control/built-in-roles/security#key-vault-secrets-user), and it is the same in every tenant. `.gitleaks.toml` allowlists exactly that value, with a comment saying what it is, as the file already does for its other documented non-secrets. Checked by running gitleaks with the config over a file naming the ID beside "secret": a finding without the entry, none with it; and over the repository's full history, clean.
