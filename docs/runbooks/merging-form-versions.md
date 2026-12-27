# Taking the form's version into a derived project

What a derived project changes when it merges the work of 27 December 2026. Why: `docs/decisions/2026-12-27-a-forms-version-belongs-to-its-typing.md`.

## What breaks for a caller

**An API client that corrects a record twice without sending a version is now refused.** The first correction of a record nobody has changed is taken without one. After that the answer is 409, "changed since you opened this, and nothing was saved", until the client reads the record, takes its `version` and sends it as `seenVersion`. In the template this is `PUT /api/v1/customers/{id}` only. In a project it is each command that calls `SeenVersion.Ensure`, and none does until the project adds it.

Before the merge, look for whatever corrects one record more than once and is not a page: a script, an import, a load test, a client of another firm. Each reads the version first, or a new version of the API is agreed with whoever runs it. Do not make the check pass without a version to spare them: that is the fault this mends.

## What each project must do

1. **Each module's context** adds `new RecordVersionsInterceptor(provider.GetService<RecordVersions>())` after `DomainEventsInterceptor`. `RecordVersionsTests` names one without it. It reports an entity with a `RowVersion` and an `Id`.
2. **Each form that corrects a record somebody else may have open**: the read model gives the record's `xmin::text` as `Version`; the command takes `SeenVersion`, its validator calls `SeenVersion.Errors`, and its handler calls `SeenVersion.Ensure` before it changes anything. The route declares its 409. The validator also refuses a NUL in each text it takes: an older form is now refused before PostgreSQL sees the text, and `NulCharacterTests` fails on the 409.
3. **The page** wraps the form in `Drawn` (`web/src/components/ui/drawn.tsx`), fills the boxes from `drawn.record` and sends `drawn.version`. `boxes` names everything the save writes, what has no box included, or a change to it is not told. A save by a button that is not the form's own calls `drawn.saved()`.
4. **A row that is its own record** (a person in a family, a fee in a list) has a `Drawn` of its own, by its own id. A record whose version is not its row's is marked `ownVersion` in the test, since no save says that it moved. Such a form closes once it has saved: what is typed after that would be taken for typed under somebody else's change.
5. **A project that has a guard of its own** against an older form keeps one of the two, and moves its forms to it: two versions of one record on one page is how this goes wrong.

## The table of forms is the project's

`web/src/test/versioned-forms.tsx` lists the forms the sweep tries: how each page is shown, what it reads, what is typed and what is sent. The template's lists the sample's one form. Keep the project's side of it in every merge, take the sample's form out with the sample, and add a line for each form of the project's own, with `vi.mock` there for whatever the pages need. `versioned-forms.test.tsx` beside it is the template's: do not change it in a project. It fails on

- a route that takes a version and is called by a page more often than it is in the table: two forms on one route are two entries;
- a `seenVersion` that does not come from what drew the boxes (a line that only hands it on goes in `handsOn`);
- a form that sends the wrong version after a colleague's change, an own save or a refused one, or that calls its own save somebody else's when somebody types on while it is on its way;
- a value the save would write over that the page does not name as changed.
