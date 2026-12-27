# A scheduled job failed, or didn't run

The Functions worker runs the timer jobs (here, the payload archive cleanup on `PayloadCapture:CleanupCron` and the idempotency record cleanup on `Idempotency:CleanupCron`) and
each writes its runs to `job_runs`. Every 15 minutes (`JobWatch:Cron`) the job watch, `JobWatchFunction`, compares
each watched job's last run with its schedule and logs what it finds. A job is watched by carrying
`[WatchedJob("<name it records under>")]` on its timer function (`FunctionsHostConfigConventionTests` fails a timer
without one, static or not); its schedule is the one its own `TimerTrigger` carries, read from the setting a
`"%Section:Key%"` names or taken as written, as a six-field or five-field cron or an `hh:mm:ss` interval, so a
derived project's new timer job is watched as soon as it is declared and its schedule is configured. A job whose
schedule setting is empty is not watched. The outbox processor writes `job_runs` too, but only for windows with activity
and on no schedule, so it is not watched here; its `Degraded` rows are read with `scripts/reporting/job-run-history.sql`.

The watch writes these lines, in fixed words (`JobWatchTests` pins them):

| Line | Level | What it means |
|---|---|---|
| `Scheduled job <name> is failing: its last run, started <time>, failed (the error is in job_runs)` | Error | The job's last finished run is `Failed`. Clears once a run succeeds. A `Degraded` run is not failing; the job logs its own Warning. |
| `Scheduled job <name> is failing: its last run, started <time>, was cancelled before it finished` | Error | The job's last finished run is `Cancelled`: the host stopped it or its time ran out. Clears once a run succeeds. |
| `Scheduled job <name> is failing: a run started <time> never finished and none has finished since (it was killed or it hung)` | Error | A run has had no outcome for `JobWatch:UnfinishedAfterMinutes` (120) and no later run finished. Raise the setting for a job that honestly runs longer. |
| `Scheduled job <name> is overdue: it last started <time> and should have run again by <time>` | Error | The job's next scheduled start is more than `JobWatch:OverdueGraceMinutes` (15) past with no new start. A job that has never run is judged from when the watch first saw it (`watched_jobs`), which a restart does not move. |
| `Scheduled job <name> cannot be watched: its schedule '<schedule>' is not a five- or six-field cron expression or an hh:mm:ss interval` | Error | The watch cannot read this job's schedule. The other jobs are still judged. |
| `Job watch: <n> scheduled jobs watched, <m> need attention` | Information | Every pass ends with it. Its absence means the worker, or its timers, or its logs are down. |

The lines reach the container's console, and that is where they are kept once published: the services export
OpenTelemetry over OTLP only (`src/StarterApp.ServiceDefaults/Extensions.cs`), which in a published environment
goes by default to the Aspire dashboard the environment hosts (memory only), and nothing sends to Application Insights. Azure Container Apps
collects every container's stdout and stderr into the environment's Log Analytics workspace, in the table
`ContainerAppConsoleLogs_CL` with the line in `Log_s` and the app in `ContainerAppName_s`
([Monitor logs in Azure Container Apps with Log Analytics](https://learn.microsoft.com/en-us/azure/container-apps/log-monitoring)).
An environment whose logs go through Azure Monitor diagnostic settings instead writes `ContainerAppConsoleLogs`,
with `Log` and `ContainerAppName`
([table reference](https://learn.microsoft.com/en-us/azure/azure-monitor/reference/tables/containerappconsolelogs)).
The queries below use the first; swap the names for the second. The worker also counts every run on the
`starterapp.scheduled_job.runs` counter (tagged `job` and `outcome`), which the Aspire dashboard shows locally.

## Alert rules

The alert rules belong to the hosting environment's repository, not here. They are log queries over the lines
above, matched on their fixed words with the job's name read from the text, since a console line carries no
structured properties. These are the four to declare, three for the jobs and one for the payload archive:

```kusto
// A scheduled job failed: fire per job, every 15 minutes over the last 15 minutes
ContainerAppConsoleLogs_CL
| where Log_s has "Scheduled job " and (Log_s has " is failing: " or Log_s has " cannot be watched: ")
| extend Job = extract(@"Scheduled job (\S+) (is failing|cannot be watched):", 1, Log_s)
| summarize count() by Job

// A scheduled job has not run: same shape
ContainerAppConsoleLogs_CL
| where Log_s has "Scheduled job " and Log_s has " is overdue: "
| extend Job = extract(@"Scheduled job (\S+) is overdue:", 1, Log_s)
| summarize count() by Job

// The watch itself is silent: fire when this returns 0 over the last 30 minutes
ContainerAppConsoleLogs_CL
| where Log_s has "Job watch: "
| count

// A payload record was lost: something was done and the archive does not have it. Fire on any, every 5 minutes over the last 5 minutes
ContainerAppConsoleLogs_CL
| where Log_s has "Payload record lost: "
| summarize count() by ContainerAppName_s
```

A lost payload record is no job. The API or the worker went on while the archive could not be written, because the channel is `FailOpen`
(`docs/decisions/2026-12-27-load-never-costs-a-record.md`). See whether the storage account answers and whether the role assignment
stands; the correlation id in the line finds the request in the logs, which is all that is left of it.

Check one real line in the workspace before declaring the rules: the console format (and whether the Functions
host prefixes the line) decides what `Log_s` holds around the fixed words. Change the wording of the lines only
together with the rules that match them.

## 1. Find out what happened

```sql
SELECT started_on_utc, completed_on_utc, outcome, summary
FROM job_runs WHERE job_name = 'payload-archive-cleanup'
ORDER BY started_on_utc DESC LIMIT 10;
```

A failed run's `summary` is `{"error": "..."}`. The job's own lines, and the host's, are in the same logs:

```kusto
ContainerAppConsoleLogs_CL
| where TimeGenerated > ago(1d) and ContainerAppName_s == "functions"
| where Log_s has_any ("fail", "error", "warn")
| project TimeGenerated, RevisionName_s, Log_s
| order by TimeGenerated desc
```

## 2. Fix the cause

- **Failing**: the error in the summary says what threw (for the cleanup, usually the archive store). The next
  scheduled run tries again; the watch reports the job until a run succeeds.
- **Cancelled, or never finished**: the run was stopped before its work was done. Look for a host restart or a
  function timeout at that time; a job stopped on every run needs a longer timeout or less work per run.
- **Overdue**: check the schedule setting the worker actually has, and look for a run with no `completed_on_utc`
  long after it started: one that hung or whose process was killed.
- **The watch is silent**: is the Functions app running, and did the host index its functions (its console shows
  `Found the following functions`)? A missing `%Section:Key%` schedule setting fails indexing for every function in
  the worker, the Service Bus subscribers included.

## 3. Run it again

A run missed while the worker was down is made up when the host comes back, because the timer sees its last
scheduled start was missed. Otherwise the next scheduled run repeats the work; there is no button for an extra run,
so bring the schedule setting forward and put it back afterwards.
