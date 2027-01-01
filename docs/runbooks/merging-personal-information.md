# Taking the two lists of what is stored into a derived project

`PersonalInformationTests` came to the template on 27 December 2026. It fails until every column of the project's database, and every field inside its json columns, is on one of the two lists in `docs/PERSONAL-INFORMATION.md`. The test is the template's. The document is the project's: keep the project's side of it in every merge.

1. **Run the test.** Take the sample's rows out with the sample. It names each column that is on neither list. Nothing else finds them all: a first version of this test, in a derived project, went by what a column is called, and missed what condition a child had and what a family said.
2. **Decide each one by what is in it.** Does it say something about somebody: who they are, what they have, did, owe or said, or what was decided about them? An outcome, a grade, an amount somebody owes and the reason for a refusal do. A key, the time a row was written and the price of a thing do not. A free text does, since it can hold anything.
3. **Give the reason.** The law, quoted from its source with the section, or the job that cannot be done without it, in words the person it is about would accept. A law that only permits something is not one that asks for it. A source that could not be read is marked UNCONFIRMED.
4. **Drop what has neither**, with its field, its box and what is in it, by a `Contract` script. That is what the list is for.
5. **An event's payload is one column and holds whatever the events say**, so it is on the first list, with what yours hold and when they go. So are an error's words and a job's summary. The payload archive is not in the database: say in the document what it holds.

The database user a project's migrator uses may add tables of its own (`schemaversions`); they are on the second list too.
