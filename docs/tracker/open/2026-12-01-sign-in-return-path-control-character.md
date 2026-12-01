# The sign-in return path may accept a path a browser reads as another site

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing

Seen in `src/StarterApp.Application/Infrastructure/Identity/Session/BrowserSessionEndpoints.cs`, `LocalPath` (line 276). It refuses a second character of `/` or `\`, which a browser reads as the start of a host. It does not refuse a control character in that place. Browsers remove tabs and line breaks from a URL before reading it, so `returnTo=/%09/other.example` would pass the check and could be read as `//other.example`.

The cause is unconfirmed. The check is confirmed by reading; whether the server lets a tab through in the `Location` header, and whether a browser then follows it off the site, was not tried.

A likely fix: refuse any control character in the path, as ASP.NET Core's own local-URL check does, and add a test for the case.
