# The tests, the local stack and the Azure server run one PostgreSQL version

- **Date:** 2026-12-11
- **Decided by:** delegated to the agent doing the review fixes of 11 December 2026
- **Status:** Accepted

PostgreSQL 16 everywhere: the Testcontainers fixture, the DAST, performance and browser scripts and the CI pre-pull name `postgres:16-alpine`; the AppHost runs that tag locally and sets the Azure flexible server to 16. `dev/StarterApp.AppHost/PostgresVersion.cs` holds the AppHost's two values.

Chosen against leaving each to its default. Aspire 17 runs 18.6 locally by default and its Azure package deploys 16 today, so a developer's stack ran a newer server than the tests and than production, and either default could move with a package update.

Why 16 and not 18: it is what the Azure package deploys and what every test already ran on, so nothing that passed changes underneath it. Moving up is one change in one place, made on purpose.

`HousekeepingConventionTests.PostgresImage_MustBeTheSameEverywhereItIsNamed` holds it.

**Re-add trigger:** PostgreSQL 16 nears the end of its support on Azure Database for PostgreSQL, or a feature of a later version is wanted; then every place moves together.
