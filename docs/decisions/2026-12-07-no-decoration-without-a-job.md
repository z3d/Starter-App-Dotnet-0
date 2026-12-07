# The page header, page and buttons carry no decoration that shows no state and points to no action

- **Date:** 2026-12-07
- **Decided by:** the owner
- **Status:** Accepted

`PageHeader` is now the serif title, its description and its actions on the canvas. The small uppercase label with a dot above the title (the eyebrow), the gradient band and the contour circles behind it are gone. The page has no fixed grain and no background glow, the rail has no corner glow, and the accent button is the flat accent. The alternative was to keep them and tone them down.

They were checked against "LLM UI smells" (https://gist.github.com/birep/bb865b2799d3f86d55fde62d7911afbb): an element that does not help a person see what the tool does, where they are or what to do next is noise. The eyebrow mostly repeated the section the rail already highlights, and the rest showed no state. The owner saw before-and-after mockups and asked for the change on 7 December 2026. The warm paper, the serif titles and the two accents stay: whether a product's theme should move away from them is a separate decision, not taken.

The statement band's glow and the empty state's glow stay for now. They sit behind a figure or a call to action, and the review did not look at them.

**Re-add trigger:** a person using a product cannot tell which section a screen belongs to from the rail and the title alone (seen in a walkthrough or reported); then add a breadcrumb, not the eyebrow.
