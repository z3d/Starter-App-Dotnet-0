# An enum in a request is read only by one of its names

- **Date:** 2026-12-21
- **Decided by:** the owner, on 21 December 2026, approving the fix a derived product made in its own tree for the template
- **Status:** Accepted

An enum value in a request (a route segment, the query, a header, or anywhere in a JSON body) is read only when it is one of the enum's names, as it was read before (a body in any case; the route, query and header binding as the framework reads it). Anything else, a number, a number in a string or a comma list, is answered 400 before the endpoint runs, with a validation problem that names the field and the names it takes ("Give one of: Pending, Confirmed, Processing, Shipped, Delivered, Cancelled."). `EnumNamesMiddleware` does it, after authentication and the rate limiter; the handler's parameters say where the bound enums are, and the endpoint's request type says where they are in a body. `JsonStringEnumConverter` in `Program.cs` refuses integers too (`allowIntegerValues: false`). The body is read as the binder reads it: transcoded when its charset is not UTF-8, and with a repeated key checked every time it appears, in any case, because the binder keeps the last. A value an endpoint parses by hand goes through `EnumNamesMiddleware.TryReadName`, never `Enum.TryParse`. `HousekeepingConventionTests.ProductionCode_ReadsAnEnumByName_NeverWithEnumParse` fails on `Enum.TryParse` or `Enum.Parse` in any other file under `src/`. `EnumName` beside the middleware reads through `TryReadName` where the caller wants the value or an exception: `Read` takes a name in any case, `ReadExact` and `TryReadExact` only the name as written.

Without it, Minimal API binding reads an enum with `Enum.TryParse` and the body's converter allowed integers. Both take a number, or a comma list OR'd into one value, before any validator sees it: `/api/v1/orders/status/Processing,Confirmed` answered for Shipped, and `"status": 1` set Confirmed. A validator cannot catch the OR'd value, which is a defined member.

The alternative was a custom JSON converter that reads names only. A derived product tried it first and dropped it: ASP.NET Core's OpenAPI document takes an enum's names only from the framework's own `JsonStringEnumConverter`, so every enum schema lost its values and the generated web client would have changed. The document is the same before and after this change (compared whole, and `TheOpenApiDocument_StillNamesEachEnumsValues` holds the `OrderStatus` schema).

What it costs a derived project:

- A request with an enum that is not a name gets its 400 before the scope, MFA, role and issuer filters, so a caller without the scope learns the enum's names. Nothing else.
- A client that sent enums as numbers is refused. The generated web client sends names; a test that posts a typed command with `JsonSerializerOptions.Web`, which writes an enum as a number, must send the name (`OrderApiTests` shows one way).
- The check follows a request type's properties by their own names, through objects and arrays to a depth of 16. An enum that is a dictionary's key or value, sits in a struct, or has its property renamed with `[JsonPropertyName]` is not checked: none is in the template, and a project that adds one extends `EnumNamesMiddleware`.
- The names compared are `Enum.GetNames`. A member renamed in JSON with `[JsonStringEnumMemberName]`, or a converter naming policy, would have its JSON name refused, and a `[Flags]` enum cannot take a combination: neither is in the template.

**Re-add trigger:** the OpenAPI document reading an enum's names from a custom converter (then a converter replaces the body half of the middleware), or a request that must carry a `[Flags]` combination or a renamed member.
