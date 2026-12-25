# StarterApp UI — the template's design system

**Status:** Adopted 31 October 2026 · **Source of truth:** `web/src/index.css` (tokens), `web/src/components/ui/` (primitives). A derived project keeps the shape, sets its own two accents in `index.css`, declares its colour themes in `web/src/palettes.ts` (below, "Colour themes"), draws its own mark in `app-shell.tsx`, and writes its screens with these primitives.

## Direction

**The figure is the picture.** People open a screen for a figure: a total, a balance, a count, what is due. Each screen's one figure that matters is set large on a dark statement band, lit from one corner by the accent and the other by the highlight, and the parts it is made of are drawn as a bar with a legend, never only listed. Around that the system stays warm paper: a plain serif title and its description at the top of every screen, cards just off the paper, an editorial serif for titles and figures and a quiet humanist sans for everything else.

Seven rules:

1. **One figure per screen is the hero.** A screen with a figure a person came for sets it on a `Statement` with `HeroFigure`; the figures that qualify it sit on the same band, not in equal boxes beside it. A screen of counts sets them on one `FigureStrip`, not a row of tiles.
2. **A figure made of parts shows its parts.** A `SplitBar` with each part named and its amount in the legend. Two figures in different money are never drawn as bars against each other.
3. **Two accents, one job each.** The *accent* marks what to act on and the first part of a split; the *highlight* marks where you are (the active rail item, the current step) and the second part. The statement band is the one place either sits at full strength as a surface. The negative red sits apart from the accent, so a refusal never reads as the brand.
4. **Numbers are data.** Tabular, slashed-zero numerals everywhere money, rates or counts appear (`.tnum`). Money shows its currency's scale and never a rounded cent.
5. **Colour never carries meaning alone.** A status or a split's part always pairs colour with a label and, where space allows, an icon; a stopped step says why in words.
6. **A staff screen is about the next decision.** A queue row names who, the next step in the accent and why, and how long it has waited (`QueueRow`, `Waited`), oldest first; a list of records opens on its stages with a count each (`StageFlow`).
7. **An estimate says so.** A figure the app worked out from tables or assumptions is labelled an estimate where it appears.

## Tokens

Defined once as CSS custom properties on `:root`, overridden for dark under `prefers-color-scheme: dark` (guarded by `:root:not([data-theme='light'])`) and again under `:root[data-theme='dark']` so an explicit toggle wins both ways. Exposed to Tailwind v4 through `@theme inline`.

| Group | Tokens | Notes |
|---|---|---|
| Surfaces | `canvas`, `surface`, `surface-raised`, `surface-sunken` | canvas is the page; surface for cards/tables/inputs; raised for popovers; sunken for table heads and wells |
| Text | `ink`, `ink-secondary`, `ink-tertiary` | three levels only |
| Lines | `line`, `line-strong` | hairlines; strong for dashed empty states and hover borders |
| Accents | `accent`, `accent-deep`, `accent-ink`, `accent-soft`, `accent-strong`; `highlight`, `highlight-ink`, `highlight-soft` | rule 3; `accent-deep` is the deeper accent behind an avatar's initials and a `deep` part of a split, so it carries `accent-ink`; `accent-strong` is the accent as text on any surface (links, eyebrows, the active tab, an accent figure, a chip on `accent-soft`), taken from `accent` at a fixed lightness. `text-accent` is for icons and strokes, never words. A derived project sets the other seven and nothing else changes |
| Glow | `card-shadow`, `glow-statement` | the soft half of `shadow-card`; the accent's light in the statement band's corner, which a theme with a pale rail turns pale |
| Sidebar | `rail`, `rail-ink`, `rail-ink-muted`, `rail-line`, `rail-active` | the rail is its own mini-palette so it works in both modes; dark in the default theme, pale in a theme that says so, and the statement band takes the same surface; the rail itself is flat |
| Semantic | `positive`, `caution`, `negative`, `info`, each with a `-soft` surface and a `-strong` ink for text on that surface or a card; `ai` for machine-made content, the same three | chips, callouts, avatars, the danger button, toned figures, stat tiles and wait times set `-strong`; the bare tone is for dots, borders, bars and icons |
| Focus | `focus` | a ring, 2 px offset, on every focusable element |
| Controls | `chevron` | a select's arrow as an SVG in `ink-tertiary` (each theme repeats it in its own), through the `select-chevron` utility; a Tailwind arbitrary value cannot hold it, because its spaces split the class (`class-names.test.ts`) |

Legacy shadcn-style aliases (`background`, `foreground`, `muted`, `border`, `primary`, `destructive`, `ring`) map onto the above so drop-in components keep working.

**Type.** Instrument Sans (UI, 14 px base at 1.5 line height), Instrument Serif (display: page titles at 2.5 rem, section titles at 1.25 rem, hero numbers at 4 to 5 rem), IBM Plex Mono (identifiers, references, keyboard hints). Loaded from Google Fonts with system fallbacks. A `Figure` in a strip is set in the sans at semibold, not the serif: at strip size the serif's thin 1 reads as an l.

**Shape and depth.** Radii 6 / 8 / 12 / 16 px; cards and tables are 12 px. `shadow-card` (the `card` utility) is the default for anything on the page; `shadow-hairline` stays for small controls; `shadow-lift` only on hover of interactive cards; `shadow-pop` only under the command palette and dialogs.

**Motion.** 160 ms ease-out default; a page rises 4 px into place as it opens (`rise`, 320 ms), as a callout does; a split bar grows in from the left (`grow-bar`, 640 ms); skeleton shimmer 1.4 s. Everything collapses to 1 ms under `prefers-reduced-motion`.

**Texture.** None: the canvas is flat, with no grain and no background glow.

## Primitives (`web/src/components/ui/`)

| Primitive | Used for |
|---|---|
| `Button` — `primary` (ink), `accent` (the accent, flat), `secondary` (card), `ghost`, `danger`, `link`; sizes sm/md/lg/icon | every action |
| `PageHeader` | the serif title at 2.5 rem (2 rem on a phone), description and actions on the canvas itself: no band, no artwork and no label above the title |
| `Card` | grouping; `interactive` adds the lift on hover |
| `Statement`, `HeroFigure` (`figures.tsx`) | the dark band for a screen's one figure: the figure in the serif at 4–5 rem, a highlight eyebrow, highlight contour lines along its foot |
| `Figure`, `FigureStrip` (`figures.tsx`) | a labelled figure with an icon; a strip sets several on one card divided by hairlines, `dark` sets one on a statement, `small` sets a value in words a size down |
| `StatTile` | one figure on a card; prefer a `FigureStrip` for several and a `Statement` for the hero |
| `SplitBar` (`figures.tsx`) | a whole and its parts: a rounded bar that grows in, and a legend naming each part with its amount; tones `accent`, `deep`, `highlight`, `positive`, `caution`, `info`, `rest` |
| `StageFlow` (`queue.tsx`) | a list's stages in order, a count each, an urgent dot on a stage with work in it; pressing one filters the list to it |
| `Queue`, `QueueRow`, `Waited` (`queue.tsx`) | a queue of items waiting on someone: who, a detail line, the next step and its reason, an amount, and how long it has waited in a tone that turns slow and late |
| `Steps` | a record's way through its stages; done in the accent with a tick, current in the highlight, a stopped step in negative with its reason as the label |
| `Avatar` | a person's initials on one of five soft hues, picked from the name |
| `DataTable`, `Th`, `Td`, `Tr` | dense lists; sunken uppercase header row, hairline row dividers, right-aligned numerals, an accent wash on hover; at phone width each row stacks as a card, every cell labelled with its column's heading |
| `Chip` — neutral/positive/caution/negative/info/ai/accent | statuses and treatments; a dot in the tone before the label, never wrapped |
| `Callout` | inline guidance; a tone's icon and a 3 px rule on its left |
| `EmptyState` | dashed well with an accent glow, an `icon` in a raised circle, serif headline, one call to action; `compact` is one line for a section with nothing in it yet (`done` turns its icon green) |
| `Skeleton`, `TableSkeleton`, `ShowMore` | loading shaped like the content; a list that comes a page at a time |
| `Field`, `Fieldset`, `Input`, `Select`, `Textarea`, `Checkbox` | forms; hint below, error replaces hint, `aria-invalid` border |
| `Form` (`form.tsx`) | every form: Enter, sent once, each wrong box says so beside itself (`Field name=`), the reason it cannot be sent (`blocked`), nothing lost in silence |
| `RecordPicker`, `MoneyInput`, `DigitsInput` | finding a record by typing, with `add` to make one in place; amounts and account numbers as people write them |
| `Panel` (`panel.tsx`) | what opens on the page when a button is pressed: comes into view, takes the focus, Escape closes it |
| `RecordList` (`record-list.tsx`) | a list with its search, its "there are more", and three different faces for none, not read and not yours |
| `ConfirmButton` (`confirm.tsx`) | what cannot be undone: whom, how much, what follows, and the focus on keeping it |
| `Kbd` | keyboard hints |

## Composite components

- **App shell** (`app-shell.tsx`): 240 px flat rail, the mark, ⌘K, the primary nav (the active item carries a highlight bar and a highlight icon; Settings shows only to an administrator), a note card, and the user card with Appearance and sign-out; below the `md` breakpoint a compact top bar (Appearance, Search and a Menu button that opens the rail as a drawer, closing when a page is chosen) plus a bottom tab bar for the items marked `mobile`. The page content rises into place on each route. Content is capped at 72 rem.
- **Command palette** (`command-palette.tsx`): cmdk over a Radix dialog; groups *Go to* and *Account*; a derived project adds *Create* and record search.

## Phone width

Every screen works at 390 px wide, switched by width alone, so a desktop browser's responsive mode shows the same and widening the window brings the desktop layout back without a reload. Below `md` (48 rem): buttons and fields are at least 44 px tall, fields set 16 px text so a phone browser does not zoom in when one is tapped, and a `DataTable` stacks its rows as cards (the component copies each column's heading onto its cells as `data-label`, and `index.css` shows it beside the value), so no page that uses it changes. Nothing scrolls sideways. The desktop layout is unchanged. `web/e2e/tests/phone-width.spec.ts` holds it: the menu, a page's controls and the way back to desktop in a 390 × 844 window.

## Colour themes

A person picks light, dark or the device's own setting from **Appearance** in the user card (on mobile, the top bar). That choice is theirs and stays in their browser (`localStorage`, `appearance.mode`). The **colour theme** belongs to the tenant: an administrator picks it on the Settings page, the API keeps it (`GET` and `PUT /api/v1/settings/appearance`, the `PUT` needing the `settings:write` scope that only the admin role is granted), and everyone in the tenant sees it.

- **Where a product declares its themes:** `web/src/palettes.ts`, one list (`id`, `label`, `description`, `swatch`) and one `defaultPalette`. The picker lists exactly what it declares, in its order.
- **Where the colours are:** the default theme's colours are the three token blocks at the top of `index.css`, so a page with no attribute is the default. Every other theme has the same three blocks in `web/src/palettes.css` under `:root[data-palette='<id>']`, and redefines every colour token, never type, shape or motion. `palettes.test.ts` refuses a theme declared without its blocks, a block nobody declared, a block missing a token, a block for the default, and a swatch that is not the theme's own accent and highlight.
- **How it switches:** `data-theme` (`light`, `dark`, or absent for the device's setting) and `data-palette` (absent for the default) on `<html>`. A theme's blocks are one step more specific than the default's, so either attribute works with either value of the other. `public/appearance.js` sets both from `localStorage` before the first paint; the app then asks the API for the tenant's theme, applies it and remembers it for next time (`src/lib/appearance.ts`). It is a file rather than an inline script because the image's CSP allows scripts from `'self'` only.
- **To change the default:** move the theme's colours into `index.css`'s blocks, move the old default's into `palettes.css` if it stays on offer, and set `defaultPalette`. A tenant that chose a theme keeps it.
- **The template offers** Teal (its default: teal and gold on warm paper, dark rail), Sky, Fresh and Coral (pale rails). A derived project keeps its own palette as its default and offers whichever of these it wants.

## Accessibility

WCAG 2.2 AA is the bar: every text-on-surface pair in both modes of every theme clears 4.5:1, and `contrast.test.tsx` measures every chip, callout, avatar, danger-button, figure, stat-tile and wait-time pair, and the shell's own (the inks on each surface, the accent as text, the accent button's ink on the accent and on `accent-deep`, the highlight's ink, the rail's inks and the highlight on the rail), in light, system dark and chosen dark for every theme `palettes.ts` declares; focus is always visible; touch targets are at least 44 px below `md`; icons are `aria-hidden` when a label is present; forms use real `<label>` wrapping and `role="alert"` errors; reduced motion is honoured.

## What this design avoids

- No decoration that shows no state and points to no action: no label above a page title, no artwork behind a header, no grain or glow on the page, no gradient on a button (owner, 7 December 2026, after the review against https://gist.github.com/birep/bb865b2799d3f86d55fde62d7911afbb).
- No row of three or four equal boxes for a screen's figures: one hero on a statement, or one strip.
- No photograph, stock image or illustration that stands in for content.
- No chart that compares money of different kinds as if it were the same.
- No third accent: the accent is for what to act on, the highlight for where you are.
- No status or part carried by colour alone.
- No proportional numerals where money or counts appear.
- No estimate shown as a fact.
- No raw colour in a component: a token first.

## How a derived project takes it

Set `accent`, `accent-deep`, `accent-ink`, `accent-soft`, `highlight`, `highlight-ink` and `highlight-soft` in `index.css` for light and dark; declare the themes it offers in `palettes.ts` with its own as the default, and drop from `palettes.css` any it does not; draw the mark; name the product in the shell. Add a token before adding a raw colour. Add a primitive before styling a one-off. A new screen starts with `PageHeader`; then a `Statement` when it has a figure a person came for, and either `DataTable` or a `1fr + 16rem` grid. Run `web/e2e/screenshots.mjs` against the dev stack to see every screen in light, dark and mobile before merging a visual change.
