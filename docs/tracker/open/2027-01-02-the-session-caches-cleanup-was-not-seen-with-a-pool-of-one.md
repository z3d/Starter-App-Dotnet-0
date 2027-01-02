# The session cache's own cleanup was never seen to run with a pool of one connection

- **Found:** 2027-01-02
- **Who can move it:** an agent
- **Waits on:** nothing

With `Maximum Pool Size=1` in the tests' connection string, `TheSessionCachesOwnCleanup_WaitingBesideAReadinessCheck_IsNotCountedAsTheRequests` waits 30 seconds for the cleanup of expired browser sessions and never sees it, each time it is run. The one connection was idle meanwhile, so nothing held it. With the usual pool the test passes. The cause was not found. What is not known is whether a process that is short of connections can go without the cleanup, and keep expired sessions.
