# A page answers where the person is looking, keeps what they typed, and asks before what cannot be undone

- **Date:** 2026-12-25
- **Decided by:** the owner (autocomplete works and flows are logical; a check that fails, in place of a note); delegated to Claude Code (its shape)
- **Status:** Accepted

People doing their ordinary work in derived projects were watched again, this time for the way through a job and not only its boxes. The same faults turned up in more than one product. A button did nothing that could be seen, because its message or its panel was off the screen. A button was grey and nobody said why. A half-typed form went when the person left to add the customer it needed. Pressing twice made two. A list stopped at fifty and did not say so, or said "none" when it had not been read. One press reversed a payment.

Each has one shared control now, and only what at least two products needed was taken:

- `Form` sends on Enter and once however often it is pressed, starts in the first empty box, and has no silent button: what is missing is said beside its box and the first takes the focus, whether the page or the API's validation problem found it. An error clears nothing.
- `Panel` and `Dialog` come into view, take the focus and give it back. `UnsavedQuestion`, once in the app, asks before a menu item, Back, a closed panel or a closed tab takes typing away.
- `RecordPicker` takes `add`: the record that is not there is made over the form and chosen, and the form is kept.
- `RecordList` searches, says when it is cut short and shows the rest, and tells "none" from "could not be read" from "not yours to see".
- `ConfirmButton` names whom and how much before what cannot be undone. `amount` has to be given, `null` where there is no money, so leaving it out is a choice.
- `useAddress` keeps a filter or the open record in the address, so Back, a reload and a link keep it.

`src/test/fields.test.ts` reads every page and now also fails on a form of its own, a submit button that goes grey, a main button beside boxes with no form, an id typed by hand, "none" said of a read whose failure is not looked at, a page of a list taken as the whole, and something undone with no question. Each rule is shown catching made-up source. What a derived project cannot mend at once goes in `src/test/fields-not-yet.ts`, with the reason; the list can only shrink.

The alternative was a form library's own components. `react-hook-form` is in the dependencies and still is not used here: the pages keep their boxes in plain state, and the five things above are not what it does.

What the test cannot see is whether the steps come in a sensible order and whether the words say what to do. That is found by doing the job.

**Re-add trigger:** None: the list is the way to leave a page out.
