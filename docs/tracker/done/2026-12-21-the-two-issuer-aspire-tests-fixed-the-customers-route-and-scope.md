# The two-issuer Aspire tests fixed the route a customer reads and the scope the customers realm offers

- **Found:** 2026-12-21
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-21

A CI diagnosis in derived products found it; the owner approved the fix in the template on 21 December 2026. `TwoIssuerAspireTests` asserted that a customer's token reads `/api/v1/settings/appearance` with 200, and asked the customers realm for the `settings:read` scope. A product that refuses that route to customers, or whose customers realm does not offer that scope, failed the tests while doing what it means to.

## What was wrong

Both were written into the test bodies, so a product could change them only by rewriting the tests on every merge. The class now holds them as two named constants, `CustomerReadableRoute` and `CustomerScopes`, with the template's values as their defaults and a comment telling a product to set them to a route its customers may read and the scopes its customers realm offers. The staff token keeps its own `StaffScopes`, and the staff checks keep the settings route. The template's tests assert what they did before.
