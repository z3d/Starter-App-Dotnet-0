# The outbound test host leaves a settings-file watcher running after it is disposed, so a derived project's tests run out of inotify instances on Linux

- **Found:** 2026-12-04
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-04

A derived project with four outbound clients failed its CI build on Linux in `OutboundClientIsolationTests`: ten cases threw `System.IO.IOException: The configured user limit (128) on the number of inotify instances has been reached` from `FileSystemWatcher.StartRaisingEvents`, under `JsonConfigurationSource.Build` in `WebApplication.CreateBuilder` in `OutboundHost`'s constructor. The Mac gate passed: macOS has no such limit.

## What was wrong

`OutboundHost` builds a `WebApplicationBuilder` per test case. The default builder adds `appsettings.json`, `appsettings.Testing.json` and `testhost.settings*.json` with reload on change, and their shared `PhysicalFileProvider` starts a `FileSystemWatcher`. `DisposeAsync` disposed the service provider built from `builder.Services`, which never owned that file provider, so the watcher lived until the test process ended: counted by reflection on the configuration's file providers, one live watcher per host after `DisposeAsync` (disposing the `ConfigurationManager` as well still left one). The isolation tests build a host for every ordered pair of clients, twice over, so the count grows with the square of the clients, and on Linux each watcher is an inotify instance out of 128 per user.

`OutboundHost` now passes `--hostBuilder:reloadConfigOnChange=false` as the builder's arguments, so the same files are read but none is watched (zero live watchers before and after `DisposeAsync`), and disposes the builder's configuration. `OutboundHostTests.TheHost_WatchesNoConfigurationFile` fails while any file source on the host reloads on change; it failed before the change.

Three other tests built a host's services without disposing the host, each leaving one watcher: `DatabasePrecisionTimeProviderTests` (the API host and the worker host), `PayloadLogFieldConventionTests` and `WorkerConventionTests`. The API and worker-operations builders take the same argument; `FunctionsApplication.CreateBuilder` watches its settings files whatever its arguments say, so that test disposes the configuration's file provider. The hosts built with `WebApplicationFactory`, `Build()` and a disposed host, or `CreateEmptyApplicationBuilder` / `DisableDefaults` leave none.
