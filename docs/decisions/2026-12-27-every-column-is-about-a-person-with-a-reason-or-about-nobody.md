# Every column stored is about a person and has a reason, or says nothing about anybody

- **Date:** 2026-12-27
- **Decided by:** delegated to Claude Code
- **Status:** Accepted

`docs/PERSONAL-INFORMATION.md` is two lists that between them hold every column of every table, and every field inside a json column. The first says what is stored about somebody, each with the law that asks for it or the job that cannot be done without it. The second says nothing about anybody. `PersonalInformationTests` fails on a column that is on neither, on both, or no longer stored, and on a reason left out. What has neither a law nor a job is dropped.

The alternative was a test that knows a personal column by its name. A derived project had one. It passed while a child's condition, how a medicine was to be given and what a family said about a disability were stored and on no list, because nothing in a column called `kind` gives it away. The next one would have been called something else again.

What it costs: a line in the second list for each new key and timestamp, written once.

The list is the project's, and starts with the sample's rows. The test is the template's.

**Re-add trigger:** None.
