# A change asked for twice, because its first answer was lost, is done once

- **Date:** 2026-12-26
- **Decided by:** the owner (what is found in one project is checked in all); delegated to Claude Code (its shape)
- **Status:** Accepted

A page tells the person that no clear answer came back and that the change may have been saved. They press again. In a derived project seventeen calls made a new `Idempotency-Key` at each press, so the API saw two different requests, and some of those moved money. The template had the other half of the same fault: `POST /api/v1/orders` has recognised a repeat since 27 September 2026 (`docs/DECISIONS.md`, "Order creation takes an `Idempotency-Key`"), and the web app never sent it a key.

- **The web app.** `useSentOnce` gives the key. The same thing asked carries the same key until it is answered; something else on the form is something else asked, and so is the next one after an answer. The key is held outside the page, so opening another record and coming back does not make a new one, and it ends: when the change is done; when it is refused and no answer was lost before; after a day; and, where the caller says what the change moves (a balance, a stock count), when that has moved since. The last may mean that the lost one was done, so the page says so and sends nothing until the next press. Each use has a name of its own, or two changes that say the same thing would share a key. The request is made of what the hook hands back, so nothing sent can differ under one key. `web/src/test/sent-once.test.ts` reads from the generated client which routes take a key and fails on a call that sends none, or one from anywhere else: the key is optional there, so the compiler says nothing.
- **A refusal after a lost answer ends nothing.** Too many requests, a sign-in that ended, a permission taken away, a part turned off: each turns the press away before the key is looked at, and says nothing about the press before. A handler may do the same with a 409, so no refusal is trusted once an answer was lost.
- **A press that was already acted on says so.** The handler that finds its key used says when it was done (`DoneBefore`, the header `Idempotency-Replayed`). The page says what was done, how much and when, and asks whether to do it again. Without that, somebody who meant to do a thing twice within a day of a lost answer would be told it was done, and it was not.
- **The question has a button of its own (`AskAgain`).** Turned into "Send another", the button that was pressed took the second click of a double-click and paid twice. The new one comes up below it, does nothing for its first second, and until it is pressed every other press gets the question again, in the hook and not only on the page.
- **The assistant's card** sends a key with every write it proposes, and no longer says "Nothing was changed" after an answer that was lost.
- **The API.** `EveryPost_TakesAnIdempotencyKey_OrSaysWhatDoingItTwiceComesTo` fails on a POST that does neither. The reasons are in `PostsWithoutAKey.cs`, which a derived project owns: keep its side in a merge. A PUT and a DELETE are left out, because doing one twice comes to the same.

The server gained that one header. The sample's customer and product take no key: a second customer is refused by its email address, and a second product is seen and deleted. A middleware that kept every answer under its key would have covered every route at once, and would have kept copies of answers about people, for longer and in one more place, to guard two routes that need no guard.

Two faults came with it, both found in the same project:

- **Enter pressed the wrong button.** A button that does not say what it is sends the form it stands in, and Enter presses the first of those. On one page it cleared what the form was about as the form was sent. `Button` is a plain button now unless it says `type="submit"`.
- **A NUL in text was a 500.** PostgreSQL keeps none, so one pasted into a search or a name failed as if the server had. It is a 400 now, wherever the refusal comes up (`ResolveExceptionStatusCode`). `NulCharacterTests` puts one in every query, header and body text the API takes, one at a time, with the rest of the request as it should be. The same request without the NUL has to be taken, or the test would pass on a body refused for something else, so a derived project plants the records its routes are asked about and gives `Sample` the values they take.

**Another tab, and the page loaded again, send the same key.** A lost answer is written to `localStorage` as its key, its time and a digest of what was asked, keyed with the session's CSRF token (`web/src/lib/sent-elsewhere.ts`). The API gives that token to every tab of the session and only memory holds it, so what is stored says neither what was asked nor of whom, and no guess can be tried against it. It goes when the change is done, or after a day.

What it does not cover: a new session, after signing in again, which has another token and so another key, and two tabs that press in the same moment.

What the tests do not see: a call made by some way round the typed client, as the assistant's is, which its own test covers.

**Re-add trigger:** None.
