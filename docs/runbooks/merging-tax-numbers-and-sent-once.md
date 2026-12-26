# Taking the tax number masks and `useSentOnce` into a derived project

What a derived project changes when it merges the work of 26 December 2026. Why: `docs/decisions/2026-12-26-a-tax-number-is-masked-but-where-the-law-needs-it.md` and `docs/decisions/2026-12-26-a-change-asked-for-twice-is-done-once.md`.

## Before the merge

If the project took an earlier copy of `PayloadSecretMasker` from a branch and it holds `OtherNumberBeforeRegex`, stop there and take this one: a few kilobytes of made-up text, sent by anybody, keep that one busy for minutes. The masker every project had before this one takes 4 to 16 seconds over 1 MiB of `"{"`, and throws into the request on `"\ud800"`, so do not leave this merge waiting.

## Changes that must happen once

1. Every call to `useSentOnce` needs a name no other call has: `useSentOnce('pay-invoice')`. Two calls with one name share keys. `web/src/test/sent-once.test.ts` fails on a missing or repeated one, and on a route that takes a key and is sent none.
2. Pass what the change moves as the last argument wherever the page has it (the balance, the stock), and leave it undefined while it loads.
3. In each handler that finds its key already used, call `DoneBefore.On` with the time it was first done. Without it the page tells somebody that it was done now, and a repeat they meant is swallowed. Do not call it when the first try was refused: its answer says so.
4. Say what is asked, and how much, as the argument after that one: `Repaying $400.00`. It begins the question the page asks.
5. A page that does not use `Form` shows `AskAgain` for a `SentBefore`, below the button that was pressed. Until the person answers it, every press of the same thing is answered with the question.
6. Two tabs, or a reload, still do a thing twice. Let the page the person lands on show the latest of what it makes, with its time.
7. `PostsWithoutAKey.cs` is the project's: keep its side, and say for each POST without a key what doing it twice comes to.

## Tax numbers

1. `PayloadSecretMasker`: add the project's own names for a tax number to `TaxNumberNames`, and for its other numbers (a policy, a licence, a member) to `OtherNumberNameParts` and `OtherNumberWords`, or one in eleven of nine digits is masked by chance.
2. `TaxNumberConventionTests` fails on an answer with a field named for one. Send its last digits under a name that says so (`taxFileNumberEnding`). A route that the law needs is listed in that test, `MayShowOne`, with the law: the list is the project's.
3. No request takes a masked value: `MaskedValuesMiddleware` answers 400. Only a body that is an `IQuery` is let through, so an intake that is sent masked card numbers by another firm must read its body itself. A form that shows a number masked must send the number only when it was typed again, and its command must read "not given" as "leave it as it is". Give each such command a test of its own. A form that is not JSON is not covered.
4. The logs mask a tax number in a property, in the words before one, and in an exception's text. An exception that held one is a `MaskedException` in the log, with its first type in the text. `SerilogConfiguration.Apply` puts every sink behind it: add one there or register it as a service, and not to the logger it is given. A host of the project's own without Serilog calls `AddMaskedLogging` last, after its providers' options, and its migrator logs through `MigratorLog.Masked`.
5. A file made for a tax office is not masked. Leave its body out of the archive, and write down why.
6. If the project encrypts the numbers it stores with the session key ring, that ring is no longer spare: losing it loses them, the application name can never change, and a backup is worth nothing until a restore has been tried with the old vault out of reach.

Tests of the archive that send JSON that is cut or wrong now find it kept only to its last whole value, and one no reader takes left out, with the reason in `payloadSkipReason`.

## Scripts over a forced table

`ForcedRowPolicyConventionTests` reads every script again, the old ones included, and may name one that has run. If it changed nothing where it should have, write a new script that does; do not edit the old one. If it was right as it is, give it a line with the reason in `ForcedRowPolicyExemptions.cs`, which is the project's. It reads a function where a script calls it, and does not read what the application or a trigger does later.
