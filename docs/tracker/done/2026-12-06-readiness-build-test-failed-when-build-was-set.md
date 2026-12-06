# The test that readiness names its build failed on a machine with BUILD set

- **Found:** 2026-12-06
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-06

`HealthEndpointTests.Readiness_RunsTheReadyAndDurableChecks` asserted that the `X-Build` header was `dev`. The API reads `BUILD` from its configuration, which includes the environment, so on a machine or a runner with a `BUILD` variable the header carried that value and the test failed.

## What was wrong

The test depended on a variable it did not set. `ApiTestFixture` now sets `BUILD` in the test host's configuration, after the environment, and the test asserts that value, so it also shows that readiness names the build it is given. The `dev` default is held by `ReadinessStatusTests.Readiness_NamesTheBuildItWasGiven_OrDev`, on a host whose configuration holds no environment variables.
