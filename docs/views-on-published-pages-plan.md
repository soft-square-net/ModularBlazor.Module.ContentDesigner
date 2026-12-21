# Plan: published pages draw blocks through Dynamic Fields views

Status: decisions 1-5 accepted as recommended, 2026-12-20. Phases 1 (PR #165) and 2 (PR #169) are merged; phase 3 is built, behind a tenant setting that is off; phases 4 and 5 are not started. "View" means a Dynamic Fields **display** (the **العروض** tab).

## The problem

The studio canvas draws a block through its field's display. The published page does not: the server draws it with
ContentDesigner's own block renderers (`NodeView` has a `BlockOverride` hook that is "none on the server"). Only node
overrides reach the page, on the element of the value the node shows.

So a layout, a style or a **formatted** date set in a display can look right on the canvas and differ on the live page.

**Goal:** the live page shows each block as the canvas does.

**Not in this plan:** AMP (see decision 3), page displays of the post kind (`full`, `full-…`), and any change to how
regions, order or ad slots are arranged.

## What makes it more than a switch

| Fact today | Consequence |
|---|---|
| The public render route is anonymous, and reading displays needs `dynamicfields.read` | the server cannot fetch displays while serving a reader; they must be saved at publish |
| Publishing already saves the field versions with the design (`PublishedFields`) | the display trees can be saved the same way |
| Mobile, Tablet and Desktop merge into one responsive page; a block takes the first view's display | a display that differs per device cannot show in that one page |
| A display has its own Mobile, Tablet and Desktop trees | same |
| `ContentDesigner.Rendering` pins `DynamicFields.Rendering` `1.0.0-preview.17` | newer display features need a release and a pin bump |

## Decisions (accepted)

1. **When is a display's look fixed?**
   **At publish**: the design keeps the trees it was published with, so a later display edit never changes a live page
   until the post is published again. The other choice, following the newest revision, needs a way to read displays
   anonymously and to drop cached pages on `dynamicfields.display-published.v1`.
2. **A display that differs by device**
   **Give that post one page per view**, using the mechanism that already serves distinct arrangements
   (`DesignOutputs`). Posts whose displays have one tree keep the single responsive page. Rejected: drawing every
   device's version and hiding the others with CSS (repeated text and images), and using only the default tree (the
   canvas and the page would still differ).
3. **AMP**
   **Keep ContentDesigner's AMP renderers for now.** AMP has a 75 KB CSS limit and its own rules; moving it is a later,
   separate step.
4. **Turning it on**
   **A tenant setting, off by default.** Nothing changes for existing pages until it is on and a post is published again.
5. **Which blocks**
   **The canvas's own rule**: the placement's display, else its block template, else the field's `default` display, else
   the block renderer. Blocks inside the body keep the field's `default`.

## Phases

Each phase is one pull request and leaves published output unchanged until phase 3 is turned on.

### 0. Get ready
- Release `DynamicFields.Rendering` with the date pattern changes and bump the pin.
- Run the block template migration where templates are still named (`?dryRun=true` first).
- **Done when:** the current tests and golden pages pass on the new package.

### 1. One rule for canvas and server
- Move the choice rule (`BlockDisplayChoice`) and the node override step (`CanvasOverrides.Apply`) from the studio into
  `ContentDesigner.Rendering`.
- Let `PageRenderer` accept a `BlockOverride`, and write one that draws a block with the display renderer, given a
  catalog of saved trees.
- **Done when:** a test renders the same block the canvas way and the server way and gets the same markup.

### 2. Save displays at publish
Built: `PostDesign.PublishedDisplays` (column `PublishedDisplaysJson`). For phase 3 to know: it is null for a design
published before this, and for one whose publisher could not read the default displays; a display the tenant has none of is
not in it. Phase 3 should draw such a block the way it does today, or ask for the design to be published again.

- At publish, resolve every display the page will use, including child displays, and store trees and revision with the
  design (a new column, a migration for each database).
- Publishing fails with a clear message if a named display cannot be read.
- **Done when:** a published design holds its trees, and editing a display afterwards changes nothing already published.

### 3. Draw published pages through them
Built: the tenant setting `drawDisplays` (off), `PageDisplays` and `SavedDisplays`; see the README, "Pages drawn through
displays". The styles needed no work: they are in MudTail's stylesheets, which pages already load. Left out: smaller
picture sizes from Storage. A post list, and the body that holds one, keeps its block renderer. DynamicFields writes a
body heading one level too low for a page (`h3` under the `h1`), so the server draws headings itself (`PageHeading`).

- Behind the setting, the server uses the override from phase 1 with the saved trees. A design published earlier has no
  trees and keeps the block renderers.
- Supply what the display renderer needs on the server (images, files, terms, people), with the same public-address and
  withdrawn-image checks the block renderers apply.
- Load the display styles (`data-df-*`, `data-mb-*`) in the page's stylesheets.
- Apply decision 2 to the page outputs, and node overrides to the trees instead of the value elements.
- **Done when:** golden pages in Arabic and English show display markup; headings, JSON-LD and the image checks are the
  same as before; a withdrawn image still shows its box.

### 4. See before switching
- In the publish preview, show "block renderers" and "views" side by side.
- Report posts whose page would change or gain per-view pages.
- **Done when:** an editor can check a post before the setting is turned on. Then check real posts in a browser: phone,
  desktop, right to left, images, embeds.

### 5. Later: AMP
Decide after phase 4, from how often AMP and web differ and what display styles cost in CSS.

## Risks

| Risk | Guard |
|---|---|
| Published pages change look | off by default, side-by-side preview, old publications untouched |
| A tenant's display hides a required value (headline, image) | the publish checks must read the drawn page, not only the design |
| Saved trees make designs large | store each display once per design |
| A custom node kind registered only in the studio | publishing refuses a kind the server cannot draw |
| Turning it off again | switch the setting off; pages go back to block renderers at the next render |

## To confirm while building

- Which image and term details the server can read anonymously for the display renderer.
- Whether the configured editorial stylesheets already include the display styles.
- Whether the resolve call returns child displays, or publish must walk `children` nodes itself.

Read from ContentDesigner `main` (`ba83d36`): `PageRenderer`, `NodeView`, `ResponsiveMerge`, `DesignOutputs`,
`DesignWorkbench`, `RenderPublished`, `BlockDisplays` and the README. Nothing was run.
