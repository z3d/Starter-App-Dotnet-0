---
paths:
  - "dev/StarterApp.AppHost/**"
  - "tests/StarterApp.AppHost.Tests/**"
  - "**/Dockerfile"
  - "src/StarterApp.ServiceDefaults/**"
---
# Aspire, the AppHost and container images

Traps that bite when the AppHost, its tests or an image build is touched. Each cost a session, and none shows up in a diff.

- **One fact in the "Aspire E2E" collection that is not skipped builds its fixture and boots the distributed app.** xUnit v3 builds no collection fixture when every fact in it is skipped (2.x did), so the `[AspireFact]` skip covers a plain `dotnet test` only while every fact there carries it. `AspireE2EFixture.InitializeAsync` also returns early when `STARTERAPP_ASPIRE_TESTS` is unset; keep that guard if the fixture is rewritten.
- **The plain chiseled runtime images carry no tzdata and no ICU.** `TimeZoneInfo.FindSystemTimeZoneById` throws `TimeZoneNotFoundException` in the container and nowhere else. An app that judges dates in a timezone or formats for a culture takes the `-extra` variant of the same digest-pinned tag.
- **Container image builds on a CRLF working tree fail formatting inside the image.** `EnforceCodeStyleInBuild` runs in the Dockerfile's build stage. Pass `-p:EnforceCodeStyleInBuild=false` to the in-container build or normalise line endings first.
- **The Service Bus emulator exits 139 when several worktree stacks are running.** Each worktree's AppHost creates its own persistent container set; at around eight the emulator segfaults and the outbox and Functions facts fail for reasons unrelated to the change. Remove stale sets (`podman ps -a`, filter by the AppHost hash suffix) before an Aspire run.
- **A value hardcoded in the AppHost is the last word.** `WithEnvironment(...)` lands in the child process as an environment variable, which outranks `appsettings` and user secrets, so it silently overrides anything a developer or a test fixture set. Anything a test may need to vary reads `builder.Configuration["Key"]` in the AppHost with the literal as the fallback.
