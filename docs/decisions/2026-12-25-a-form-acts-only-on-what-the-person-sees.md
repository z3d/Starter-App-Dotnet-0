# A form acts only on what the person sees, and fills in what is known

- **Date:** 2026-12-25
- **Decided by:** the owner (autocomplete works and flows are logical; a check that fails, in place of a note); delegated to Claude Code (its shape)
- **Status:** Accepted

People doing their ordinary work in a derived project were watched through each step. Three faults could have hurt somebody. A payee was checked, its number corrected on the screen, and the first number saved. Two forms searched for a person by name and used the first match without showing who it was. Beside those, almost no box told the browser what it was for, amounts were refused as a bill prints them, and records were found by typing their numbers.

The web app now has the controls that make the right thing the easy one:

- `RecordPicker`: type part of a name or number, see the matches with what tells them apart, choose. Nothing is chosen until the person chooses it; changing the text undoes the choice; the list says when it is cut short; `chooseOnly` fills in the one there is.
- `MoneyInput` takes "$1,250.00" and says beside the box when it cannot read an amount. `DigitsInput` takes "999-001" and "100 000 003". Both bring up a number pad and leave nothing for the browser to offer the next person.
- `answerFor(mutation, onScreen)`: the answer to a check, only while the boxes still hold what was asked.

`src/test/fields.test.ts` reads every page and fails on a box about a person or an account that says nothing to the browser (`autoComplete`, with a token on a person's own form and `off` at a counter), a number without a number pad, the first match of a search used unseen, and one call built on another's answer without `answerFor`. It reads labels written in the page; a label built at run time is not seen, and it says nothing about whether the steps are in a sensible order: that is found by doing the job.

A derived project meets this at its next merge. What it cannot mend at once goes in `src/test/fields-not-yet.ts` with the reason; the list can only shrink. The last two kinds are mended and never listed: they act on the wrong person.

**Re-add trigger:** None.
