# A signed-in write to an unknown `/api` path answers 405 Method Not Allowed instead of 404

- **Found:** 2026-12-04
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-04

A derived project saw `POST /api/v1/<unknown>` from a signed-in caller answer `{"title":"Method Not Allowed","status":405}`. A `PUT`, `PATCH` or `DELETE` to an unknown `/api` path, or a write to an unknown path under another server prefix such as `/health`, did the same. Before the API served the web app (`2026-12-04-the-api-serves-the-web-app.md`) each answered 404, and that decision says an unknown `/api` route or a write anywhere meets routing and the authorization fallback as before. An anonymous caller was still told 401, so only a signed-in write showed it.

## What was wrong

The shell was a route, `{*path:regex(^(?!(api|health|…)(/|$)).*$)}` mapped for `GET` and `HEAD` and ordered last. Routing's HTTP method policy chooses among the candidates while it walks the route table, before any route constraint is checked, and a catch-all is a candidate for every path. For a write to a path no other route matched, the shell was the only candidate, it did not allow the method, and the policy chose its own "405 HTTP Method Not Supported" endpoint. That endpoint has no constraint, so the regex that keeps the shell off the server paths never ran. A `GET` reaches the constraint, so a read of an unknown `/api` path was already 404.

The shell is no longer a route. `WebAppHosting.UseWebAppFallback` runs straight after `UseRouting`, and when routing matched no endpoint and the request is a `GET` or `HEAD` outside the server paths (`IsWebAppRequest`), it gives the request the shell's endpoint, anonymous and not rate limited, before authorization runs. Routing never sees the shell, so every server path answers exactly as it would without it, and a wrong method on a real route is still 405. A signed-in write to a client route is now 404, as before the API served the site, not 405.

`WebAppHostingTests.ASignedInWriteToAnUnknownServerPath_IsTold404_AsIfTheShellWereNotThere` (`POST`, `PUT`, `PATCH` and `DELETE` under `/api`, and writes under `/health` and `/openapi`) failed with 405 before the change. `AWrongMethodOnAKnownApiRoute_IsStillTold405` holds the real 405s.
