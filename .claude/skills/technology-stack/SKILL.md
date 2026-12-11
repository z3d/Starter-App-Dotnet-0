---
name: technology-stack
description: Why the custom mediator exists, its dispatch pipeline, and where dependency versions live. Use when adding dependencies or working on the mediator pipeline.
user-invocable: false
---

# Technology Stack

Every package version is pinned in `Directory.Packages.props` — read it rather than any list in a doc. `.csproj` files carry versionless `PackageReference` entries; a `Version=` attribute is a CPM error.

## The rules

- **FsCheck is on 3.x** — a major bump from 2.x with a different API surface (`Gen.OneOf` and friends). Don't paste 2.x examples.
- **Every `Aspire.Hosting.*` package is on one version, and the AppHost is a plain `Microsoft.NET.Sdk` project** that adds the API and the migrator with `AddDotnetProject(name, path)`: no `Aspire.AppHost.Sdk` (obsolete since Aspire 17) and no `ProjectReference`. A convention test holds both. The Aspire CLI is pinned in `.config/dotnet-tools.json` at that same version and the AppHost builds with `AspireCliInvocationMode=DnxPinned`, so a bump moves the props file and the tool manifest together (`AspireCli_IsPinnedAtTheHostingVersion_AndTheAppHostRunsThatVersion`). Publish output comes from `dotnet aspire publish`, never from `dotnet run` in publish mode, which Aspire 17 refuses.
- **MediatR is prohibited** (commercial licence); the custom mediator in `src/StarterApp.Application/Infrastructure/Mediator/` replaces it. The request pipeline is, in order: feature-toggle gate → validators → pipeline behaviors (registration order, first = outermost) → handler.
- **`[FeatureToggle("name")]` is checked before validators and every behavior**, so a disabled feature is never served from cache — `FeatureDisabledException` → 503. Request types only, unique names, explicit config entry per toggle (convention-enforced); a missing entry means off, and start-up refuses a configured key no toggle declares.
- **Don't reintroduce per-call reflection into dispatch.** The typed wrapper is built once per request type and cached; every send after that is a dictionary lookup plus a typed call. → [reference/mediator-internals.md](reference/mediator-internals.md)

## Depth

| Topic | Reference |
|---|---|
| Dispatch internals: wrapper caching, `SendAsync` shape, behavior composition | [reference/mediator-internals.md](reference/mediator-internals.md) |

## Related skills

- `cqrs-patterns` — the handler contracts this dispatches to
- `data-access` — EF Core and Npgsql configuration
