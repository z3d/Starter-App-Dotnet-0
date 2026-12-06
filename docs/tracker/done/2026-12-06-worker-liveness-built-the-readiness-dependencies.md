# The worker's liveness address was answered by the readiness class, so a dependency that could not be built failed liveness

- **Found:** 2026-12-06
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-06

A review on 6 December 2026 found that the worker's `/api/health/liveness` was an instance method on `HealthFunction`. The Functions host builds the class before it calls an instance method, and the class's constructor takes `WorkerHealth`, the clock, the configuration and a logger. `WorkerHealth` is built from the Service Bus client and the database's data source, so a setting either cannot be built from threw in the constructor, liveness answered 500, and a platform whose restarting probe reads liveness would restart a worker that was running. The rule that liveness checks nothing is in `docs/decisions/2026-12-04-health-liveness-and-readiness.md`.

## What was wrong

Commit 85a8958 moved liveness from `AliveFunction`, a static method on a class given nothing, into `HealthFunction`, and removed the test that held it there (`TheLivenessCheck_TakesNothingThatCouldFail`, from commit 2084bdc). Liveness is now `LivenessFunction`: a static method on a class with no constructor parameter and no field, reading the time from `DatabasePrecisionTimeProvider.Instance`. The address, the function's name and the answer are unchanged, and readiness stays on `HealthFunction`. `WorkerHealthTests.TheLivenessCheck_TakesNothingThatCouldFail` is back, on the new class, and `TheWorkersOnlyHttpAddresses_AreItsProbes` again names the class behind each address; both fail against the class as it was.
