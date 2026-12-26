# A tax number is masked everywhere but where the law needs it

- **Date:** 2026-12-26
- **Decided by:** the owner, 26 December 2026: "Yes tax numbers should be masked except where legally required"
- **Status:** Accepted

Australian law makes it an offence to "record another person's tax file number or maintain such a record", or to "divulge or communicate" it, except "to the extent required or permitted by, or reasonably necessary in order to comply with an obligation imposed by, a taxation law" (Taxation Administration Act 1953 s 8WB(1), (1A)(a), https://www.legislation.gov.au/C1953A00001/latest/text, read 26 December 2026). An archive or a log line is a record of one that no taxation law asks for.

- **The payload archive, the audit file and the logs.** `PayloadSecretMasker` masks a tax number as it does a secret: by the name of its field, in Australia's words and other countries' (a tax file number, a tax identification number, a tax reference number, a social security number); by the words beside it in free text, however the number is spaced, in a body, a path or a query; and by an Australian tax file number's check digit where there are no words. A word that names another kind of number ("account 123456782", "receipt") wins over the check digit, and a tax word wins over that. `TaxNumberMaskingOperator` runs the same mask over every ordinary log line, and `TaxNumberLogEnricher` finds what that cannot see: a number logged as a number, another country's by the name of its property or the words before it, and `MaskedExceptionSink`, which stands before every sink, one registered as a service included, masks one in an exception's text. The worker logs through `MaskedLoggerFactory` (`AddMaskedLogging`) and the migrator through `MigratorLog.Masked`, which do the same: PostgreSQL quotes the row that broke a rule. The masks read what anybody sends, before sign-in, so each reads it once, however it was written (`PayloadPatternCostTests`). A body that cannot be read, half a surrogate pair in it, a name given twice, deeper than 64, or a hundred strings that only look like JSON, is left out of the archive whole, and the record says so. JSON that is cut, by the size limit or in a string inside another body, or that goes wrong further on, is kept as far as a JSON reader reads it: the value it was in is dropped whole, and the record says that the rest is left out. Until 26 December 2026 such a body was masked as text, and showed a secret that was cut before its closing quote, one under an escaped name and one in a string of JSON; what is in an archive from before may hold them. A body that is no JSON is masked as text, by the names and words in it.
- **Answers.** `TaxNumberConventionTests` fails on an answer with a field named for one. A screen shows its last digits. A route made for a person who must see one is listed there with the law that needs it; it belongs to a tax role alone, and each look is recorded.
- **A mask is never saved.** A form that shows a number masked, sent back as it stands, would write the mask over the number. `MaskedValuesMiddleware` refuses a request that holds one, with a 400 that names the field. A query sent as a body is let through: the assistant is sent what the person was shown.
- **An ABN is not masked.** It is on a public register.

A file made for a tax office is not masked, being what the law asks for, and its records run numbers together where no mask can find one. The project leaves that body out of the archive and says so in a decision of its own.

One nine-digit number in eleven passes the check digit by chance, so a number in free text with nothing beside it to say what it is is now and then masked. A field named for an account, a phone or a reference is not tried.

What it does not do: encrypt a number the project stores, or take one out of a note kept in the database. Those are the project's.

**Re-add trigger:** None.
