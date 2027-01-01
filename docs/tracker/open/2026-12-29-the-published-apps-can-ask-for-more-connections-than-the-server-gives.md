# The published apps can ask for more database connections than the published server gives

- **Found:** 2026-12-29
- **Who can move it:** the owner, then an agent
- **Waits on:** the owner's figures for a real deployment: the database server's size, and the most replicas of the API and the worker

The AppHost publishes PostgreSQL at Aspire's default size, B1ms, which gives an application 35 connections, and the two apps with `minReplicas: 1` and no `maxReplicas`, for which Azure Container Apps allows 10. A process's pool goes to 40, so one busy API alone can pass 35; the server then refuses it and Npgsql closes the whole pool (`docs/decisions/2026-12-29-a-processs-database-pool-fits-the-server.md`). Before that decision it was 100.

Read from the published Bicep and from Azure's own pages on connection limits and scaling. Not seen on Azure: nothing was deployed for this.

A size of 8 for the published apps was tried and taken out. It fits 35 only with one replica of each app through a rollout, and it stalled the worker until the inbox was limited to half its pool.

What is left: with the three figures, set the server's size, `maxReplicas` and `Maximum Pool Size` together in the AppHost, and hold the sum in `PublishedShapeTests`.
