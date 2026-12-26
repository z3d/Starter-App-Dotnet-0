# A text column that holds an enum took any text

- **Found:** 2026-12-26
- **Who can move it:** nobody; fixed
- **Waits on:** nothing
- **Done:** 2026-12-26

Found in derived products, where a number stored in such a column was read back as one of the enum's members. The owner asked on 26 December 2026 for the check in every product, always.

## What was wrong

`orders.status` had no CHECK. The application reads an enum only by one of its names, but nothing stopped another writer storing `1` or `Pending,Shipped`. Scripts 0015 and 0016 add `ck_orders_status` as `NOT VALID` and then validate it.

`EnumColumnConstraintTests` now holds the rule: it reads every registered context's model and fails on a text column that holds an enum and has no validated CHECK naming exactly the enum's names. It failed on `orders.status` without the two scripts and passes with them. An Expand script may add that one form of CHECK and no other, since the previous build writes only the enum's names.

## What it does not see

An enum stored as a number, and a column no context maps. The shapes it does not look for are in `docs/tracker/open/2026-12-26-the-enum-check-test-does-not-see-an-enum-in-a-list-or-json.md`.

## What the second agent's review changed

Each was seen failing before it was fixed.

- The test took any check that held the names and no `<>`, so `NOT (status IN (...))`, `status IN (...) OR length(status) < 3` and `lower(status) IN (...)` all counted. Only a check that is wholly the list, with or without `IS NULL`, counts now.
- It walked entities, so it missed an enum in a complex type or in a second table, and read a column two contexts map as the first one's enum. It now reads the tables of each context's model.
- The exception for an Expand script let four things through: a check that leaves out a name an earlier one allowed, which the previous build still writes; one validated in the script that adds it; checks on several existing tables in one script, which blocks reads and writes of all of them while it waits for the last; and a names check on a column that holds no enum. Each is refused. A constraint written as a second action of an `ALTER TABLE`, or without a name, was not looked at at all, and is.

`EnumCheckMigrationSecondAuthorTests` runs the two scripts over a table that holds rows: an order in every status is kept as it was; one with `1`, `Pending,Shipped` or `pending` stops 0016, which names the check and the table and changes nothing, and the run succeeds once the row is corrected.
