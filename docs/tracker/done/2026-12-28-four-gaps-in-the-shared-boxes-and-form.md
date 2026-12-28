# A shared box could stop the page, and a form could say "above" of nothing above

- **Found:** 2026-12-28
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-28

Found in a derived product, by a second reading of its forms, and confirmed here.

## What was wrong

- `MoneyInput` given an amount of more than two decimals, and `DigitsInput` given a number that holds a space, set their text on every render and the page stopped with "Too many re-renders". They show what they were given; the money box is marked as one that cannot be read, so the form is not sent.
- A form whose problem belongs to a box that is not on the screen said "One thing needs an answer above". It says what is wrong.
- An amount that cannot be read inside a folded part stopped the form with nothing to see. The part is opened.
- In a change the assistant proposes, a number box that may be left empty and holds something that is no number ("1e") was sent as left empty. It is asked for again.

Each has a test that failed before the fix.
