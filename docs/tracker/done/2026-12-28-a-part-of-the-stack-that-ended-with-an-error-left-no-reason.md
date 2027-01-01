# A part of the stack that ended with an error left its exit code and no reason

- **Found:** 2026-12-28
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-28

Found in a derived product, where a nightly run said only that the API had ended with exit code 1.

## What was wrong

When the Aspire tests' stack does not start, the timeout names every resource with its state. The workflow keeps the containers' logs, but the API, the web app and the migrator run as processes, whose output nothing kept. The report now adds the last 40 lines of each part that ended with an error or did not start. `ResourceReportTests` holds it with made parts and no container, and failed before the change.

The first version, taken as the derived product has it, asked for a log by the resource's name and got nothing: the log is kept under the name of the running instance, so it is asked for by the resource. That was seen by booting the stack with a migrator broken on purpose, which now ends with the migrator's own exception; the test cannot see it, since a stack that was never started keeps no log.

What else the derived product changed does not apply here: this repository's `aspire` job already runs the end-to-end tests alone, and its browser job already keeps the API's log.
