# A form's version belongs to its typing

- **Date:** 2026-12-27
- **Decided by:** delegated to Claude Code
- **Status:** Accepted

A form that corrects a record saves what is in its boxes over whatever is there. So it sends the version of the record it was filled in from (`SeenVersion`), and the API answers 409 to one that has been overtaken. That holds only while the version sent is the one the boxes stand on.

**It comes from two places only:** the record the boxes were filled in from, and the answer to the form's own save, which gives the version that save made. Nothing else on the page moves it, the person's own other acts included. `Drawn` (`web/src/components/ui/drawn.tsx`) holds the record, the boxes and the version together, and is the only place a `seenVersion` comes from.

- **The page reads a newer record:** a form nobody has typed in is filled in again. Beside one that somebody has, the page says so and leaves the boxes alone. It gives what is on file now and what is in the boxes, for everything the save writes, whether or not it has a box.
- **The person chooses.** One press takes what is new into the boxes and keeps the rest of what was typed. Where both changed the same box, a second button keeps what was typed there.
- **It says who, when it can be told.** The record says when it was last changed and whether by whoever is reading it (`last_updated_by`), and a project that knows names gives the name. After a lost answer the change may be the form's own, so nobody is named.
- **`versioned-forms.test.tsx` tries every form that sends a version**, changes each value of its record in turn, and fails when the save would write over one the page does not name. It reads from the generated client which routes take a version, and fails on a form that is not tried. The forms are listed in `versioned-forms.tsx`, which is the project's.

A request with no version is taken only while the record has not been changed since it was made.

Against: moving the version on after another save of the page's own, so that the person is not asked about their own doing. It was built three ways, on what was read last, on when it was read, and on what each save said it had replaced, and a reader found a way through each by which an old value went back over a new one.

What it costs: somebody who changes one part of a record while typing in another is asked about it, with one press to go on.

**Re-add trigger:** None.
