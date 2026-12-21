# Three role test files were committed executable

- **Found:** 2026-12-21
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-21

A CI diagnosis in derived products found it; the owner approved the fix in the template on 21 December 2026. `IssuerRoleMappingTests.cs`, `RoleAuthorizationTests.cs` and `TwoIssuerRoleTests.cs`, added in 4609687, were mode 100755 in git; every other C# file is 100644.

## What was wrong

The cause is unconfirmed: a file written through a Windows drive mounted in WSL commonly comes out executable, and git records the mode it finds. `git update-index --chmod=-x` sets the three to 100644; their content is unchanged.
