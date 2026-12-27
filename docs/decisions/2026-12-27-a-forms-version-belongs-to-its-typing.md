# A form's version belongs to its typing

- **Date:** 2026-12-27
- **Decided by:** delegated to Claude Code
- **Status:** Accepted

A form that corrects a record saves what is in its boxes over whatever is there. So it sends the version of the record it was filled in from (`SeenVersion`), and the API answers 409 to one that has been overtaken. That holds only while the version sent is the one the boxes were drawn from. A page that reads the record again, after another of its own saves for example, and sends the version it read last tells the API that somebody has seen a change they have not.

- **One helper holds the two together.** `Drawn` (`web/src/components/ui/drawn.tsx`) keeps the record as it was when the boxes were filled in, gives the form that and its version, and is the only place a `seenVersion` comes from.
- **Something newer is read:** a form nobody has typed in is drawn again, boxes and version at once. Beside one that somebody has, the page says so, shows what changed and leaves the boxes alone. What it compares is everything the save writes, whether or not it has a box.
- **The page's own save of another part of the record** moves the version only when it was the only change. The API says so: each save answers with `Record-Versions: id:from:to`, where `from` is what the save replaced (`RecordVersionsInterceptor`). The save is refused unless `from` still stood, so nobody else's change lies between the two, and a form goes on only along a chain of these from its own version. Only an answer that the change was made is told or believed: a save that was rolled back names a version that never was. What is typed while the form's own save is on its way stands on the version that save made.
- **`versioned-forms.test.tsx` tries every form that sends a version**: a colleague's change under what is typed and before it, and an own save before and after one. It changes each value of the record in turn and fails when the save would write over one the page does not name. It reads from the generated client which routes take a version, and fails on a form that is not tried. The forms are listed in `versioned-forms.tsx`, which is the project's.

A request with no version is taken only while the record has not been changed since it was made.

Against: comparing each box on the server, which needs every record's fields twice; and moving the version after an own save without asking, which a derived project did, and old details went back over newer ones.

What it costs: somebody typing is stopped when a colleague changes another part of the record. The page says that, and lets them go on with one press.

**Re-add trigger:** None.
