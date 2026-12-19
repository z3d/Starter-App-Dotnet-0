FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:aff8e56307cc2389d1b07d60a2d9512402361d445be6e24630e1edf89ae50bcd AS build
WORKDIR /src

COPY Directory.Build.props .
COPY Directory.Packages.props .
COPY .editorconfig .
COPY BannedSymbols.txt .
COPY NuGet.config .
COPY src/StarterApp.Functions/StarterApp.Functions.csproj src/StarterApp.Functions/
COPY src/StarterApp.Functions/packages.lock.json src/StarterApp.Functions/
COPY src/StarterApp.ServiceDefaults/StarterApp.ServiceDefaults.csproj src/StarterApp.ServiceDefaults/
COPY src/StarterApp.ServiceDefaults/packages.lock.json src/StarterApp.ServiceDefaults/
COPY src/StarterApp.Application/StarterApp.Application.csproj src/StarterApp.Application/
COPY src/StarterApp.Application/packages.lock.json src/StarterApp.Application/
COPY src/StarterApp.Domain/StarterApp.Domain.csproj src/StarterApp.Domain/
COPY src/StarterApp.Domain/packages.lock.json src/StarterApp.Domain/
COPY src/StarterApp.SharedKernel/StarterApp.SharedKernel.csproj src/StarterApp.SharedKernel/
COPY src/StarterApp.SharedKernel/packages.lock.json src/StarterApp.SharedKernel/
# --locked-mode: fail the build if the resolved graph diverges from packages.lock.json,
# matching CI, so the image ships exactly the audited dependency closure. Locked mode is also
# the default in Directory.Build.props; the flag says it here.
RUN dotnet restore src/StarterApp.Functions/StarterApp.Functions.csproj --locked-mode

# The worker runs the application's handlers in its own process, so it builds the application project, which embeds the migrator's scripts, and ships the API's appsettings.json.
COPY src/ src/
# Style is enforced by the format gate and the CI build on the canonical checkout; the image
# build only packages. Re-running IDE style analysis here makes the build depend on the
# checkout's line endings (a CRLF working tree fails IDE0055 under the pinned SDK while the
# same tree passes locally), so a Windows clone cannot build the image the E2E suite boots.
RUN dotnet publish src/StarterApp.Functions/StarterApp.Functions.csproj -c Release -o /app/publish -p:EnforceCodeStyleInBuild=false

# The digest is the linux/amd64 build itself, not the index over it, so an ARM host needs no --platform (a registry build scanning this file cannot read one); Dependabot would pin the index, so it leaves this image alone and the digest moves by hand.
# This digest is the build tagged 4.1056.250-2-dotnet-isolated10.0 (9 December 2026), the first to carry .NET 10.0.16; the rolling tag named here had not reached it on 11 December. It also carries apt 2.8.4ubuntu0.1 and glibc 2.39-0ubuntu8.13.
FROM mcr.microsoft.com/azure-functions/dotnet-isolated:4-dotnet-isolated10.0@sha256:34c0af9ccd5e8a43149a474c52f089ef38f25d6c07467cc0f1c6347fe79ce429
# The base ships C build headers (libc6-dev pulls in linux-libc-dev, whose kernel CVEs fail the scan); nothing at runtime uses them.
# login/passwd upgraded for CVE-2026-150246 (fixed in 4ubuntu3.4; Functions bases to 15 Dec 2026 ship 3.2): drop once the base carries it.
RUN apt-get purge -y linux-libc-dev libc6-dev libc-dev-bin libcrypt-dev rpcsvc-proto \
 && apt-get update \
 && apt-get install -y --only-upgrade --no-install-recommends login passwd \
 && rm -rf /var/lib/apt/lists/*
WORKDIR /home/site/wwwroot
# Baked-in default for the cleanup timer schedule (hourly). The TimerTrigger's
# %PayloadCapture:CleanupCron% lookup fails function indexing when the setting is absent,
# which would take down the Service Bus subscribers in the same worker; deployments override
# this env var to change the schedule.
ENV PayloadCapture__CleanupCron="0 0 * * * *"
ENV JobWatch__Cron="0 */15 * * * *"
ENV Idempotency__CleanupCron="0 30 3 * * *"
COPY --from=build /app/publish .
# Non-root like the API and migrator: the base image already gives $APP_UID /home and a world-writable
# Secrets directory, so the one change is listening above 1024.
ENV ASPNETCORE_URLS=http://+:8080
# Readiness names it (X-Build), so a deploy can tell the new container from the one it replaces.
ARG BUILD=dev
ENV BUILD=$BUILD
USER $APP_UID
