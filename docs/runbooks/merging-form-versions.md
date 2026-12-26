# Taking the form's version into a derived project

What a derived project changes when it merges the work of 27 December 2026. Why: `docs/decisions/2026-12-27-a-forms-version-belongs-to-its-typing.md`.

1. **Each module's context** adds `new RecordVersionsInterceptor(provider.GetService<RecordVersions>())` after `DomainEventsInterceptor`. `RecordVersionsTests` names one without it. It reports an entity with a `RowVersion` and an `Id`.
2. **Each form that corrects a record somebody else may have open**: the read model gives the record's `xmin::text` as `Version`; the command takes `SeenVersion`, its validator calls `SeenVersion.Errors`, and its handler calls `SeenVersion.Ensure` before it changes anything. A client that sends no version is refused once the record has changed, so look for scripts and tests that correct one record twice.
3. **The page** wraps the form in `Drawn`, fills the boxes from `drawn.record` and sends `drawn.version`. `boxes` names everything the save writes, what has no box included, or a change to it is not told. A save by a button that is not the form's own calls `drawn.saved()`.
4. **Two records of one page** (a row in a list that is its own entity) each have a `Drawn` of their own, by their own id. A record counted by a version that is not its row's is marked `ownVersion` in the test: no save moves it.
5. **`web/src/test/versioned-forms.tsx`** is the project's: keep its side, and list each form. The test beside it is the template's. It fails on a form that is missing, and on a `seenVersion` that does not come from what drew the boxes.
