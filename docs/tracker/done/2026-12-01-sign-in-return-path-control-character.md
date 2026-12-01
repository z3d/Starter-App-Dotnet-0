# The sign-in return path may accept a path a browser reads as another site

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-02

Seen in `src/StarterApp.Application/Infrastructure/Identity/Session/BrowserSessionEndpoints.cs`, `LocalPath` (line 276). It refuses a second character of `/` or `\`, which a browser reads as the start of a host. It does not refuse a control character in that place. Browsers remove tabs and line breaks from a URL before reading it, so `returnTo=/%09/other.example` would pass the check and could be read as `//other.example`.

The cause is unconfirmed. The check is confirmed by reading; whether the server lets a tab through in the `Location` header, and whether a browser then follows it off the site, was not tried.

A likely fix: refuse any control character in the path, as ASP.NET Core's own local-URL check does, and add a test for the case.

## What was wrong

Confirmed on 2 December 2026, and it was an open redirect. A small Kestrel app with the same check and the same `Results.Redirect` answered `returnTo=/%09/other.example` with `Location: /<tab>/other.example`; a carriage return or a line feed in that place gave a 500, because Kestrel refuses those in a header, but it lets a tab through. The WHATWG URL parser, which browsers follow, resolves that location against the site to `https://other.example/`. So a link to the sign-in route could send a person to another site after a real sign-in. It was not tried in a real browser.

`LocalPath` now refuses a control character or a backslash anywhere in the path, as well as a second character of `/`, and answers `/`. `BrowserSessionTests.ReturnTo_OnlyEverNamesAPathOnThisSite` covers tab, carriage return, line feed and four other control characters in second place and at the end, a backslash later in the path, and a path with a query string and fragment that still passes; `ReturnTo_WithATabABrowserWouldDrop_SendsThePersonHome` goes through the sign-in and asserts the callback redirects to `/`. Both failed before the change.
