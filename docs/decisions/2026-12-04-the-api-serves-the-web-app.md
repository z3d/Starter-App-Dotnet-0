# The API serves the web app's built files on its own origin, and the nginx web image is gone

- **Date:** 2026-12-04
- **Decided by:** the owner
- **Status:** Accepted
- **Replaces:** docs/DECISIONS.md "The web app is the client half of the identity seam (2026-10-11)", its "a static bundle behind nginx deploys anywhere"

The web app was a static bundle in an nginx image of its own: nginx served the files with a fallback to the shell for client routes, proxied `/api` to the API on the same origin so the session cookie stayed the site's own, and set the site's security headers. **The choice:** the API image builds the web app (a `node` stage in `src/StarterApp.Api/Dockerfile`) and serves `wwwroot` itself (`WebAppHosting`): the files with `UseDefaultFiles` and `UseStaticFiles`, and the shell for any read outside the server paths (`UseWebAppFallback`, after routing, for a read no route matched; as a route it made routing answer a write to an unknown `/api` path with 405). One origin by construction, with no proxy. `web/Dockerfile`, `web/deploy/` and the web image's scan and publish are gone.

**Why.** The nginx image was a fourth image to patch and scan, and it fell behind: on 25 November 2026 every product's web image was sixteen of nginx's published fixes behind. Its proxy settings (SNI to a shared ingress, forwarded headers) were configuration that only a deployed run exercised. With the site in the API, a product can deploy the API as code to a host that supplies the runtime, with no image for the web app at all.

**What stays the same.**
- **The response headers.** The site's own Content-Security-Policy (`WebAppHosting.ContentSecurityPolicy`, the policy nginx sent) goes on the shell and the files in every environment; the API's other responses keep theirs. The shell is never cached and the hashed files under `/assets` are cached for a year, as before.
- **The audit trail.** Payload capture skips a read of the site, as it skips the probes: with nginx in front the API never saw a page load, and the shell and the scripts carry no one's data. Every call the page makes is under `/api` and is still captured.
- **What a caller without a session sees.** The shell is served only for a `GET` or `HEAD` outside the server paths. An unknown `/api` route, or a write anywhere, meets routing and the authorization fallback as before (an anonymous caller is told 401, not 404).
- **Local development.** The Vite dev server still serves the app and proxies `/api`; with no `index.html` in `wwwroot` (or under `WebApp:Root`) the API serves no site.

**The server paths are a list a test holds.** `WebAppHosting.ServerPathPrefixes` names every prefix the API answers (`/api`, the probes, `/openapi`, `/scalar`), and `ApiConventionTests.EveryRoute_IsUnderAPathTheApiAnswersItself_SoTheWebAppNeverTakesIt` fails a route mapped outside them, because such a route would be skipped by capture and shadowed by the shell. A product with a route of its own outside `/api` (an MCP endpoint, say) adds its prefix.

**What it costs.** A web change ships with an API deploy; the generated client already ties the two together. The API serves the static files; they are small and cached, and a CDN can go in front of the same origin if load ever calls for it.

**Re-add trigger:** a deployment that must serve the site from a different origin or a CDN with its own origin; then a separate host for the site comes back with its own recorded decision.
