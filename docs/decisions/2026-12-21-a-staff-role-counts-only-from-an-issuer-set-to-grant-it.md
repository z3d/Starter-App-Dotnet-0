# A staff role counts only from an issuer set to grant it

- **Date:** 2026-12-21
- **Decided by:** the owner, 19 and 21 December 2026 (flock-status `docs/DECISIONS.md`): "Staff roles from a second issuer are filtered the same way as scopes: a role counts only from an issuer set to grant it", and that the starter carries roles so products take them by merge; which roles the template counts as staff roles was chosen by the agent that built it and is the owner's to confirm
- **Status:** Accepted

The template now reads roles. Each issuer names the claims its roles are in, `Identity:Issuers:<name>:RoleClaims` (`roles` unless set; space-separated, repeated or a JSON array, as scopes are). `JwtIdentityMiddleware` puts them on `ICurrentUser.Roles`, `GET /api/auth/session` returns them as `roles`, and a route requires one with `RequireRole(...)`: any one of the roles named in a call admits the caller, every call must be met, and a caller with none gets 403 `insufficient_scope`.

Each issuer also has `Identity:Issuers:<name>:GrantsStaffRoles`. Unset, it is true for the default issuer and false for every other one, as `GrantsElevatedScopes` is (`2026-12-15-an-elevated-scope-counts-only-from-an-issuer-set-to-grant-it.md`). When the identity is mapped, the roles in `StaffRoles.All` are dropped unless the token's issuer grants them, so `ICurrentUser`, every `RequireRole` check and the session see the token as if it never carried them. Roles outside the set pass from any issuer: a customer issuer's own roles are its users' to hold. A project on one issuer changes nothing: its one issuer is the default.

The alternative was `RequireIssuer` on every staff route, which is what a product could already do. It was found not to hold in products: a customer issuer's `principal` role passed agentdesk's staff role checks and its `practice-admin` passed Accounting's, because the route checked the role and not who issued it. A role name is a string the other party's directory chooses; a route that forgets `RequireIssuer` fails open, and a setting that is off unless turned on fails closed. `RequireIssuer` stays, for a route that is for one issuer's users whatever they hold.

## Which roles are staff roles

`staff`, and nothing else in the template. The template checks no role itself, so the set could have been empty; it holds `staff` because that is the role products that keep staff and customers apart already name for their staff (Insurer and agentdesk both have `Roles.Staff = "staff"`), and so a test can prove the filter against the template as it ships. No template route requires it, so nothing that worked before stops working. A derived project adds every role its staff routes check (agentdesk's `principal`, Accounting's `practice-admin` and the like) to `StaffRoles.All` when it takes this by merge, and leaves out roles meant for a second issuer's own users.

## What it does not do

It does not stop the default issuer granting a staff role to the wrong person; that is the provider's role assignment. It does not rename or qualify a second issuer's roles: a role outside `StaffRoles.All` with the same name as one a staff route checks passes, which is why every role a staff route checks belongs in the set.

**Re-add trigger:** a project whose staff roles differ by issuer (one issuer may grant one staff role and not another); then the setting becomes a list of roles per issuer. Never back to routes alone.
