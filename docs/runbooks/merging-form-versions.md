# Taking the form's version into a derived project

What a derived project changes when it merges the work of 27 December 2026. Why: `docs/decisions/2026-12-27-a-forms-version-belongs-to-its-typing.md`.

## What breaks for a caller

**An API client that corrects a record twice without sending a version is now refused.** The first correction of a record nobody has changed is taken without one. After that the answer is 409, "changed since you opened this, and nothing was saved", until the client reads the record, takes its `version` and sends it as `seenVersion`. In the template this is `PUT /api/v1/customers/{id}` only, which now answers 200 with the customer and its new version, and answered 204 before. In a project it is each command that calls `SeenVersion.Ensure`, and none does until the project adds it.

Before the merge, look for whatever corrects one record more than once and is not a page: a script, an import, a load test, a client of another firm. Each reads the version first, or a new version of the API is agreed with whoever runs it. Do not make the check pass without a version to spare them: that is the fault this mends.

## What each project must do

1. **Each form that corrects a record somebody else may have open**: the read model gives the record's `xmin::text` as `Version`, when it was last changed as `ChangedAt` and whether by the reader as `ChangedByMe`; the command takes `SeenVersion`, its validator calls `SeenVersion.Errors`, its handler calls `SeenVersion.Ensure` before it changes anything, and its answer gives the version the save made. The route declares its 409. The validator also refuses a NUL in each text it takes: an older form is now refused before PostgreSQL sees the text, and `NulCharacterTests` fails on the 409.
2. **Who changed it** needs a column, `last_updated_by`, by a script for each table. `DomainEventsInterceptor` fills it in for an entity that has a `LastUpdatedBy`, and takes the caller as its second argument: give it in each module's registration. A project that knows its people's names gives `ChangedBy` too, for somebody else. A change made by SQL or by `ExecuteUpdate` moves the version and not this column, so the page would say "You made the last change" to whoever changed it before that: set the column in each such statement, or leave `ChangedByMe` out for that record. Script 0017 is the sample's own and fails where the `customers` table is gone: a project that took the sample out leaves the script out too.
3. **The page** wraps the form in `Drawn` (`web/src/components/ui/drawn.tsx`). `fill` gives what the boxes hold and `words` names everything the save writes, what has no box included. The boxes read `drawn.values` and write `drawn.set`; a box with a state of its own is not kept or taken with the rest. Every save goes through `drawn.save`, whichever button it is.
4. **A row that is its own record** (a person in a family, a fee in a list) has a `Drawn` of its own.
5. **A project that has a guard of its own** against an older form keeps one of the two, and moves its forms to it: two versions of one record on one page is how this goes wrong.

## The table of forms is the project's

`web/src/test/versioned-forms.tsx` lists the forms the sweep tries: how each page is shown, what it reads, what is typed and what is sent. The template's lists the sample's one form. Keep the project's side of it in every merge, take the sample's form out with the sample, and add a line for each form of the project's own, with `vi.mock` there for whatever the pages need. `versioned-forms.test.tsx` beside it is the template's: do not change it in a project. It fails on

- a route that takes a version and is called by a page more often than it is in the table: two forms on one route are two entries;
- a `seenVersion` that does not come from what drew the boxes (a line that only hands it on goes in `handsOn`);
- a form that sends the wrong version after any change to the record or a refused save, that calls its own save a change, or that loses what was typed when it takes what is new;
- a value the save would write over that the page does not name as changed.
