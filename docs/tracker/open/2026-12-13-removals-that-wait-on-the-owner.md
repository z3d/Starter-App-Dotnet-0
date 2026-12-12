# Seven removals found by the removal-on-merit pass wait on the owner, because a passing test pins each

- **Found:** 2026-12-13
- **Who can move it:** the owner
- **Waits on:** the owner's yes or no on each item

The pass over the template on 13 December 2026 (`.claude/skills/removal-on-merit/SKILL.md`) found code with no production caller that a passing test reads or asserts. Rule 5 of the skill stops there. Each item says what the test would lose.

1. `UpstreamServiceException.Unreachable` has no production caller; production uses `NotAnswered`. `UpstreamFailureTests.ProblemDetail_NamesTheServiceOnlyInDevelopment` builds its exception with it and asserts its message.
2. `CacheInvalidator` returns without invalidating when nobody is signed in. Every handler that calls it authorises first, so production does not reach the branch, and if it did a committed write would skip invalidation with no log line. `CacheInvalidatorTests.InvalidateProductAsync_WithoutIdentity_IsANoOp` pins it.
3. `JwtIdentityMiddleware` falls back to a built-in issuer when `IdentityIssuers` is not registered. `AddIdentityIssuers` always registers it; only `JwtIdentityMiddlewareTests` reaches the fallback, because its context has no services. The tests would be given the registration, with the same assertions.
4. `PayloadCaptureSink` appends the audit line itself when it is built without the background queue. The host always supplies the queue; five test files build the sink without one, and `PayloadCaptureTests.CaptureAsync_WhenOnlyTheAuditAppendFails_IsNonFatal_EvenUnderFailClosed` asserts the inline path.
5. The three-argument `PayloadEntityReferenceExtractor.Extract` is called only from `PayloadCaptureTests`.
6. In the web app, `statusTone` and `currentFbtYear` in `web/src/lib/format.ts` have no caller since `StatusChip` was removed in this pass; `web/src/lib/format.test.ts` asserts both. `currentFbtYear` is also a rule that looks regulatory and names no source.
7. In the web app, `currentPalette` in `web/src/lib/appearance.ts` and `connectionState` in `web/src/lib/connection.ts` are read only by tests, which would read the page attribute or the hook instead.

Also for the owner, with no test involved: `src/StarterApp.DbMigrator/Program.cs` falls back from the `database` connection string to `postgres` and then `DefaultConnection`. Nothing in this repository sets either, and a server-level `postgres` string would migrate the wrong database. A deployment or a person running the migrator by hand may set one, which the repository cannot show, so the fallbacks are kept.
