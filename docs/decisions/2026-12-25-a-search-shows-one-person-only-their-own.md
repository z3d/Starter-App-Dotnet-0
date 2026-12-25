# A search shows a person only what is theirs, and leaves no names behind

- **Date:** 2026-12-25
- **Decided by:** the owner (a type-ahead must not show one customer to another; a test to catch it); delegated to Claude Code (its shape)
- **Status:** Accepted

A box that offers matches is a search over people. It can leak on the server (the wrong person is answered), on the screen (a counter's screen faces the customer) and in the browser (the next person at a shared computer). Each now has a check that fails.

- **The server.** `AnotherPersonsRecordTests` plants one record with a made-up name and, signed in as somebody else, asks every read of the API for it (`LeakSweep`): with nothing, with each text the read searches by, and by the record's own id. The name must be in no answer, and nothing but "none" may be answered about the record's id. The owner's own sweep must find it, so the test cannot pass by being blind. Routes are read from the API's description, so a new one is covered when it is added. A derived project plants its own people and asks as each kind of person it keeps apart.
- **The screen.** `RecordPicker` names nobody, and asks for nobody, until two letters are typed. `listAtOnce` is for things and for a person's own records.
- **Two that read the same.** Showing less about people made two of one name look identical, and choosing the wrong one can give somebody sight of another's record. `RecordPicker` chooses neither of two whose name and `detail` are the same, and says so: the page has to show what tells them apart.
- **The address.** What was typed to find somebody is not put in the page's address, which the browser keeps in its history. A filter, a tab and an internal id may be. `fields.test.ts` fails on the first.
- **Other tabs.** Signing out in one tab left another tab showing the same person's records, also after the next person signed in. The tabs now tell each other who is signed in, and for which organisation; a tab also asks when it is looked at again, and when Back restores it from the browser's memory. One that belongs to somebody else empties itself and leaves.
- **The browser's store.** Every answer of the API says `no-store`, so none is kept on a shared computer's disk.

What this does not cover: a name in a write's answer (a duplicate that says who it matched), a picker's `detail` that says more than is needed to tell two people apart, and a search text in a GET's query, which a proxy in front of the API may log. The first two are for the reader of a change; the third is for whoever sets up the proxy.

**Re-add trigger:** None.
