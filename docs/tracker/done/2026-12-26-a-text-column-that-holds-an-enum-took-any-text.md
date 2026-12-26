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

An enum stored as a number, and a column no context maps.
