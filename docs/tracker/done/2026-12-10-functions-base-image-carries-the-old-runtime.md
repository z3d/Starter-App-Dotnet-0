# The Functions base image still carries the .NET 10.0.15 runtime

- **Found:** 2026-12-10
- **Who can move it:** an agent
- **Waits on:** Microsoft publishing an `azure-functions/dotnet-isolated:4-dotnet-isolated10.0` image that carries .NET 10.0.16
- **Done:** 2026-12-11

The .NET advisory of 10 December 2026 (GHSA-jhxf-6qff-p2jg, CVE-2026-128145, denial of service, high) covers the runtime up to 10.0.15. The API, migrator and build images are pinned to their 10.0.16 digests and `global.json` to the 10.0.405 SDK. The Functions image could not follow: its newest build on that day (created 8 December 2026, linux/amd64 digest `sha256:20d2411f05ae…`) was pulled and its files listed, and it still ships `Microsoft.NETCore.App/10.0.15` and `Microsoft.AspNetCore.App/10.0.15`. So the Functions Dockerfile keeps its earlier digest, and the image scan of the Functions image is expected to report the runtime until a new base is out. To check: read the tag's index for the linux/amd64 digest, pull it, and list `usr/share/dotnet/shared/Microsoft.NETCore.App/`; when it shows 10.0.16, pin that digest (the single-platform one, as the Dockerfile's comment says) and close this.

## What was wrong

The rolling tag `4-dotnet-isolated10.0` still pointed at the build with .NET 10.0.15 on 11 December 2026, but a newer build was published under its own version, `4.1056.250-2-dotnet-isolated10.0` (created 9 December). Pulled and listed, it ships `Microsoft.NETCore.App/10.0.16` and `Microsoft.AspNetCore.App/10.0.16`, with apt 2.8.4ubuntu0.1 and glibc 2.39-0ubuntu8.13. The Functions Dockerfile pins that build's linux/amd64 digest and no longer upgrades apt or glibc by hand. So the check above should read the versioned tags as well as the rolling one (`/v2/azure-functions/dotnet-isolated/tags/list`). One finding is left in that image, in the host's own `Microsoft.AspNetCore.Mvc.NewtonsoftJson` 10.0.0 (CVE-2026-133292), which `.trivyignore` skips until 24 December 2026.
