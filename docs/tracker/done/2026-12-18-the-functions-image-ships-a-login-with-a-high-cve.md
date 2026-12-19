# The Functions image ships a login package with a HIGH CVE, so every product's image scan fails

- **Found:** 2026-12-18
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-18

## What was wrong

From 17 December 2026 the `docker-build (functions)` job's "Scan the image" step failed in every derived product's CI: Trivy found CVE-2026-150246 (HIGH, shadow-utils local privilege escalation) in `login` 1:4.13+dfsg1-4ubuntu3.2, fixed in 4ubuntu3.4. The pinned Functions base (4.1056.250-2-dotnet-isolated10.0) ships 3.2, and so does the newest build of the rolling tag checked on 18 December (published 15 December, sha256:df80951e…), so moving the digest would not fix it.

The runtime stage of `src/StarterApp.Functions/Dockerfile` now upgrades `login` and `passwd` from Ubuntu's archive in the same step that purges the build headers, and removes the apt lists after. Checked on 18 December 2026 by building that stage on the build machine: `login` and `passwd` at 4ubuntu3.4, and Trivy (the CI's own binary, CRITICAL and HIGH, unfixed ignored, this repository's `.trivyignore`) reports 0 findings where it reported 2 before. The upgrade comes out once a pinned base carries 3.4.
