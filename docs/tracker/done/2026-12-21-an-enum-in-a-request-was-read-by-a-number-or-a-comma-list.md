# An enum in a request was read by a number or a comma list, not only by one of its names

- **Found:** 2026-12-21
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-21

A derived product found it in its own tree, from the template's code; the owner approved the fix in the template on 21 December 2026. `GET /api/v1/orders/status/{status}` parsed its segment with `Enum.TryParse`, so `/status/1` answered for Confirmed, `/status/99` for no status at all, `/status/%20Pending` for Pending and `/status/Processing,Confirmed` for Shipped (2 | 1 = 3). `PUT /api/v1/orders/{id}/status` took `"status": 1`, `"status": "1"` and `"status": "Confirmed,Processing"` and ran the handler with them. Minimal API binds an enum in the query, a header or a route segment with `Enum.TryParse` in the same way; the sample has none of those, a derived project will.

## What was wrong

Both readers, `Enum.TryParse` in binding and `JsonStringEnumConverter` with integers allowed, accept a number, or a comma list OR'd into one value, before any validator sees it. `EnumNamesMiddleware` now refuses any enum value in the route, the query, a header or a JSON body that is not one of its names, with a 400 naming the field; the converter refuses integers; the sample's hand-parsed segment goes through `EnumNamesMiddleware.TryReadName`. Why a middleware and not a converter: `docs/decisions/2026-12-21-an-enum-in-a-request-is-read-only-by-one-of-its-names.md`.

Tests that failed before the change: `EnumNameTests` (the sample's route segment: a number, an undefined number, a comma list and a leading space; its body: a number, a string number and a comma list) and `EnumNamesMiddlewareTests` (routes standing in for a derived project's: a number and a comma list in the query, a nullable query value, a query array, a route segment and a header; in a body a number, a string number, a comma list, a nullable member, an array element and a member of a nested object, each refused under the field where it is). Both hold that a name is still read (in a body in any case), and `EnumNameTests.TheOpenApiDocument_StillNamesEachEnumsValues` that the document still lists `OrderStatus`'s names. `OrderApiTests` and `TenantIsolationApiTests` sent `UpdateOrderStatusCommand` with the default client options, which write the enum as a number; they were rewritten to send the name.
