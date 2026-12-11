# Content Designer Studio: UX research

Status: research only, nothing implemented. Date: 2026-12-11. Base: `origin/main` 6e675f3 (Platform v1.0.0-preview.34).

This report covers six topics. Each has options and a recommendation:

1. What is hard in the Studio today
2. Views that do not depend on each other
3. Ads in each view
4. A dock layout by role
5. Four design mockups
6. Toolbar and icons

The questions for you to decide are [at the end](#decisions-for-you).

Section 7 adds the sidebar template library you asked for (mockups E1 and E2).

The template library is the first thing to build. Its plan, with Arabic and right-to-left as the designer's default, is in [template-library-plan.md](template-library-plan.md), with an Arabic mockup (E3).

The ad slots plan (approach A2, an Ad slot block placed per view, with the `ads.place` permission) is in [ads-slots-plan.md](ads-slots-plan.md).

The new Studio layout, role workspaces and Lucide icons (decisions 1, 4 and 5, answered 2026-12-11) are planned in [studio-layout-plan.md](studio-layout-plan.md).

How the new and old Studios live together: they are two Studios in one codebase, with a switch. The new one runs next to the classic one on `main`, behind a tenant setting and a per-user toggle, and there is no long-lived branch.

Folders:

- `current/`: screenshots of the Studio as it is today, taken by earlier browser-test sessions on 2026-12-05 to 2026-12-08.
- `mockups/`: the four proposed designs as PNG files.
- `mockups/src/`: the HTML sources of the mockups. They use the shared `mock.css` and Lucide icons; render them at 1440×900 to rebuild the PNGs.

> I could not take new screenshots. The Arabic newsroom demo that was running on ports 5170–5190 fails to load `Module.ContentDesigner`: it reports "Could not load file or assembly 'soft.square.net.DynamicFields.Rendering'". I did not stop or change that demo, and I did not touch the SeoFlow playground on ports 5070–5090.

---

## 1. What is hard today

| Current Studio, 1366 px, English | Arabic, dark, writer acting as someone else |
|---|---|
| ![](current/01-studio-en-ltr-1366.png) | ![](current/04-studio-writer-actas.jpg) |
| **Arabic, dark** | **Narrow window, 714 px** |
| ![](current/02-studio-ar-rtl-dark.jpg) | ![](current/03-studio-narrow-714.jpg) |

The pain points below are ordered by how much they hurt, and each one cites its evidence.

1. **Docks inside a dock.** The Designer pane holds its own dock with Canvas, Properties and Toolbox (`Panels/DesignerPanel.razor:24`, saved layout key `contentdesigner.studio.designer.layout.v1`). That dock sits inside the outer Studio dock, which has 13 panes (`Studio/StudioPanels.cs:10-39`). So you see two rows of tab strips and two sets of pin, split and maximize buttons. On a 1366 px screen the canvas gets about 400 px of width (screenshot 01). Properties sits in a 160 px column whose labels are cut off ("Inherit from (").
2. **You cannot tell which views an edit changes.** Today an edit can reach other views in five ways:
   - Edits to the structure (regions, adding, removing or moving blocks) change **every web view** (`DesignEditor.cs:181-190`).
   - Edits to order, hidden, span or style first detach the view, so the view silently stops inheriting (`DesignEditor.cs:51-58`).
   - Views that inherit follow Mobile. The only sign of this is a small ↰ glyph on the view tab.
   - The canvas toolbar has an "All views" checkbox (`DesignEditor.Overrides.cs:41-46`).
   - "Save to display draft" changes a DynamicFields display that **every page using that display** shares (`DisplayPromotion.cs:15-28`).

   None of these show up at the point where you make the edit.
3. **The toolbar is a row of icons without labels, mixed with developer controls.**
   - It has 11 to 13 buttons that show only an icon (`Pages/Studio.razor:43-162`). Their names are in tooltips only.
   - Three settings sit next to Save and Publish: the "Hidden" checkbox, a direction `<select>` and a free-text culture box. Few people need those settings while they work.
   - Reset layout, Focus and Full screen are in the main bar too.
   - Below about 1100 px the bar wraps to two rows (screenshots 02 and 03).
4. **The canvas toolbar draws Unicode characters instead of icons:** ×, **B**, ⇤ ↔ ⇥, ◉/◌, ↺ and ⋯ (`Panels/CanvasToolbar.razor`). They look different in each font, do not mirror right to left, and do not match the rest of the Studio.
5. **Too many panes, mostly hidden.** In the Arabic shots, Toolbox, SEO, Assistant, JSON-LD, Workflow and Activity are folded into vertical side strips with rotated text. More panes are behind overflow counters ("» 2", "» 5"). New users do not find them.
6. **Every role gets the same Studio.**
   - None of the Studio's `DockPanel` declarations sets `Permissions`, so a writer sees the designer's panes (Structure, Outputs, Formats, JSON-LD), as in screenshot 04. Rights only make the Studio read-only, through `Locked` and the banners.
   - The platform's catalog could already hide panes by permission (`ClientModuleCatalog.cs:141`). The Studio does not use it.
7. **Layouts are stored in the browser only.**
   - The dock keeps its layout in localStorage (`MudDock.js:63-67`). It does not follow the user to another machine.
   - To add the Workflow pane, the layout key had to be bumped to `…layout.v3`. That reset everyone's arrangement.
   - The platform already has a per-user store, `IUserPreferences`, which the dock does not use.
8. **The page frame takes space from the canvas.** The app sidebar, the app header, the Studio bar, the post line ("Unit… Categories…") and the banners together take about 200 px of height before the dock starts. Focus mode fixes this, but you have to turn it on (Ctrl+Shift+F).
9. **Checks have to be asked for.** The Problems pane says "Not checked yet" until you press Check. Its view filter (All, Mobile, Tablet, Desktop, AMP) shows counts, but finding a problem's place on the page takes extra clicks.
10. **The canvas does not match the published page.** Node overrides are drawn on the canvas (`CanvasOverrides.cs`). But `RenderPlacement` has no `Nodes` field (`ContentDesigner.Rendering/Model/RenderModel.cs:25-34`), so the server-rendered, published HTML drops them. A user who styles one part of a block sees a result that is never published. This is a real bug and is listed under follow-ups.

Smaller points:

- Empty states are long sentences ("Select a block, a value or a region on the canvas, in Structure or in Contents.").
- Each content card in Contents is about 160 px tall.
- The live/polling tag uses words where a status dot would do.

---

## 2. Views that do not depend on each other

### How it works today (facts)

- **Data.** `DesignViews(Mobile, Tablet, Desktop, Amp)` plus one design-wide `Format`. Each `ViewDesign` holds its own copied `Region`s and `Placement`s and an optional `InheritsFrom`. The starter design has Tablet, Desktop and AMP all inherit Mobile (`Core/Designs/DesignViews.cs:19-30`).
- **Output.** There are **two pages, not four.**
  - Mobile, Tablet and Desktop are merged into **one responsive HTML** page. The DOM order comes from Mobile; Tablet and Desktop add `-md`/`-lg` attributes and `data-mb-order-md/-lg` (`ResponsiveMerge.cs:8-23`).
  - AMP is a separate page (`PageRenderer.AmpAsync`).
- **Why structure is shared.** One HTML document can have only one DOM tree. So the three web views *must* share regions and parents, and this is why structure edits reach all of them.
- **JSON-LD.** It is already in `<head>` on both pages. DynamicFields' `PageHead` writes it, and a `<script type="application/ld+json">` fallback exists (`PageRenderer.cs:91-103`). There is one JSON-LD block per post.
- **Publishing** stores the design JSON, not HTML. Pages are rendered when requested and cached by tenant, post, version, culture, amp/web, format and fingerprint (`RenderPublished.cs:18-70`). Elsa is a gate, not a render step.
- **Versions.** The stored `DesignViews` has no schema version. Old data is handled by tolerant reading plus one-time migrators such as `PageColors.Migrate` and `BlockTemplateMigration`. Design files carry `CurrentVersion = 1`.

### Options

| | V1: explain the current model | V2: four separate designs, four outputs | **V3: separate views with copy-on-write ("start from Desktop, then diverge")** |
|---|---|---|---|
| Model | No change. Add "Applies to" chips, a structure lock icon and a view × item matrix | Each view has its own full tree; no inheritance | Each view has its own full tree. A view is either **Linked** (follows a base view live) or **Own** (a copy that remembers `Base` and `BaseVersion`, so it can be re-synced later with a diff) |
| Structure differs per view | No | Yes | Yes |
| Outputs | 2 (responsive web + AMP) | 4 | Up to 4. Views that are Linked share their base's output |
| Effort | S | L | M–L |
| Risk | None; but the user's complaint stays | Content drifts between views; four times the work | Medium: serving must pick the output for each device (below) |

### Recommendation: V3

**Data model** (`DesignViews` schema version 2):

```jsonc
{
  "schema": 2,
  "views": {
    "desktop": { "mode": "own", "regions": [...], "placements": [...] },
    "mobile":  { "mode": "own", "base": "desktop", "baseVersion": "d7c1…", "regions": [...], "placements": [...] },
    "tablet":  { "mode": "linked", "base": "desktop" },
    "amp":     { "mode": "own", "base": "mobile", "baseVersion": "a90e…", "regions": [...], "placements": [...] }
  },
  "format": null
}
```

- **The edit rule becomes one sentence:** "an edit changes the view you are in and every view Linked to it". The special rule that structure edits go to all web views is removed. The Properties pane shows the views an edit reaches as chips you can switch on or off (mockups A and C). Choosing more views is an explicit action, never a hidden checkbox.
- **Fork, Link and Re-sync** are commands in the toolbar and on the view tabs:
  - **Fork** (copy from…) turns a Linked view into an Own copy.
  - **Link** throws away the view's own copy and follows a base again.
  - **Re-sync** shows a 3-way diff between `baseVersion`, the current base and the view, then applies only the parts you pick. It reuses the existing `RevisionCompare` and `RevisionDiffWindow`.
- **Content stays shared.** Values, props and the post document stay one per post, so the text is never forked. Only the arrangement and style are. A new SEO check warns when Mobile is missing a block that Desktop has, because Google indexes the mobile version first.

**Output, with JSON-LD in the `<head>` of every output:**

- `PageRenderer.RenderViewAsync(view)` renders **one full HTML document per view**.
  - Every document gets the same `PageHead` (OG tags, hreflang, canonical, and JSON-LD built once by `FieldsApi.BuildJsonLdAsync`).
  - All outputs carry the same `@id` and `mainEntityOfPage`. AMP keeps `rel=amphtml` and its canonical link.
- **Size win.** A page for one view no longer needs the `-md`/`-lg` attributes, so each page is smaller.
- **Shortcut.** When all three web views are Linked to one base, the renderer can still emit the single responsive page as it does today.

**Serving:** the server picks a web output per request.

- Use dynamic serving on the same URL, with `Vary: User-Agent, Sec-CH-UA-Mobile` and `Accept-CH`.
- The render cache key gains `view`.
- CDNs must respect `Vary`. Without client hints, the fallback is the user agent, then Desktop.
- Separate mobile URLs (`m.`) are possible but not recommended: they need cross-annotations and double the URLs.

**Publishing:**

- `PublishDesignHandler` renders and checks every distinct output: AMP through `AmpChecker`, and the JSON-LD check on each output.
- The `design-published.v1` event lists the outputs.
- Elsa's `design` publish check reports problems per view.
- The `RenderPlacement.Nodes` gap from §1.10 must be fixed in the same change, so that what you see is what gets published.

**Migration** (lazy and idempotent, in the style of `PageColors.Migrate`):

- A view with `InheritsFrom: X` becomes `{mode: linked, base: X}`.
- A view with its own design becomes `{mode: own, base: mobile, baseVersion: <hash of today's Mobile>}`. Today's web views already share one structure, so nothing breaks and the published HTML is the same.
- Published designs migrate on read. The page bytes change only on the next publish, because the responsive shortcut keeps today's output for Linked views.
- Design files move to `FormatVersion 2`, and the importer upgrades version 1 files. Restoring a revision goes through the same migrator.

---

## 3. Ads in each view

### What exists

- **`ModularBlazor.Modules.Ads.Server`** (phase G1 merged) holds one versioned settings document per tenant:
  - `Slots` (`SlotType`: Code, Kind, AdUnit, Sizes per min-width, Reserve for mobile and desktop).
  - A closed set of `SlotKinds`: `top-banner`, `in-article`, `mobile-anchor`.
  - `Sections` rules (including `InArticleEvery`), floors, ads.txt, ads-off posts, CMP and labels.
  - An anonymous `GET /api/ads/public/page?post=&section=&lang=` that returns `PageConfig{gpt, cmp, label, targeting, slots[]}`.
- **MudTail** has `data-mud="ad-slot"` (`src/ads/plugin.js`, `runtime.js`, `gpt.js`, `consent.js`, `prebid/`). It reads `<script id="mud-ads-config">`.
- **Module.Site** injects the slots into finished HTML (`AdsInjection.cs`):
  - top-banner after the `<h1>`;
  - in-article after every Nth `<p>`;
  - the anchor before `</body>`.

  **It skips AMP.**
- **Video ads:** the MudTail player and the break editor are merged (Platform #173/#174). The recorded decision is that the break editor is an admin page, **not** part of the Content Designer. VAST and IMA are planned for M3, and the Ads Server has no video-plan endpoint yet.
- **AMP ads** (`amp-ad` with RTC to our Prebid Server) are planned for phase G5. Nothing is built.
- **Content Designer and DynamicFields have no ad block, field kind or placeholder.**

### Options

| | A1: rules only (today) | **A2: an Ad slot block** | A3: an Ad DynamicField kind |
|---|---|---|---|
| Who places ads | Site, from the section rules | A designer places a block in a view; rules still fill in-article | Writers, as a content value |
| Placement per view | No, the same HTML for every view | Yes: each view has its own placement, sizes and AMP variant | Weak (a value is shared by all views) |
| AMP | Skipped | `amp-ad` / `amp-sticky-ad` as the block's AMP component | Needs a renderer anyway |
| Cost | 0 | M: block, Studio pane, Ads Server `placed` kind, Site "design wins" | L: `PropertyKind` is a closed enum touching `FieldJsonSchema`, the validator, the editor form and the builder |
| Fit | No control per post or per view | Ads are layout, and so is a block | Mixes ads into content and the JSON-LD source |

**Recommendation: A2, a block and not a DynamicField kind.** Ads are part of the page layout, not post content. The existing per-post switch is already the Ads Server's `AdsOffPost`, so no field kind is needed for that either.

- **Block.** `block:ad-slot` is owned by the design, like `related-links` in `Model/BlockCatalog.cs`. Its data is `{slotCode, sizesOverride?, reserve?, lazy?, amp:{type:"doubleclick", layout:"fixed"|"responsive", width, height, rtc?, sticky?}}`.
  - **Web renderer:** `<div class="mud-ad" data-mud="ad-slot" data-ad-id="{slotCode}-{placementId}">`.
  - **AMP renderer:** `<amp-ad type="doubleclick" data-slot="/network/{adUnit}" width height layout rtc-config>` (or `<amp-sticky-ad>` for the anchor). It adds the `amp-ad` extension script, and `AmpChecker` validates the result.
  - **Size per view:** each view places or omits its own slot. For example, the sidebar 300×600 is in Desktop only, the anchor is in Mobile and AMP only, and the top-banner is 320×50 on Mobile and 728×90/970×250 on Desktop.
- **Who owns the code.** The block renderer (registered through `BlockRendererRegistry.With(...)`), the Studio pane "Ad slots" (a `DockPanel` for `contentdesigner`, permission `ads.place`) and the toolbox entry come from the **Ads Server's client package**. That keeps the Content Designer free of any reference to ads.
  - If that client package grows too large, split it out as `ModularBlazor.Modules.Ads.Designer`, following the ads naming rule.
- **Ads Server changes:**
  - a `placed` slot kind;
  - a page config that returns slots by code for the placements the design lists;
  - the `amp` fields of a slot type;
  - G5 RTC.
- **Site changes:** when the design has placed slots of a kind, Site does not inject that kind itself ("design wins"). In-article rules still apply.
- **Checks:**
  - the slot count per view is within the policy;
  - every slot reserves its space (layout shift);
  - no ad sits directly under the headline on Mobile;
  - a slot in AMP has an AMP variant;
  - there is at most one `amp-sticky-ad` per page.
- **Video:** the Video block only references a video's ad plan by id. Breaks are edited on the admin page, as already decided.
- **Studio preview:** a "Preview fills" switch draws sample creatives in the reserved boxes. The striped placeholders in the mockups show the default.

---

## 4. Docks, permissions and per-user layouts

### Principles

1. **One dock level.**
   - The nested Designer dock goes away. Canvas becomes a document tab, as do Outputs and Compare.
   - Properties, Blocks and Structure become ordinary panes.
   - MudTail's dock already supports groups, splits, auto-hide, maximize and `addPanel`. MudTail's floating windows (`MudWindowManager`) are kept for dialogs such as Diff and Import.
2. **Panes declare permissions.** Adding `Permissions` to `[DockPanel]` makes the catalog hide the pane with no other code.
   - That filter works per tenant. Rights scoped to a unit or a press are still enforced by the session (`Locked`). A pane that is visible can still be read-only.
3. **Workspaces.**
   - A workspace is a named default layout per role, picked from a "Layout: …" menu (mockup A) or a role switch (mockup D).
   - The user's own changes are saved per user and per workspace.
   - "Reset" goes back to the role default, not to a hard-coded default.

### Proposed permissions

The names follow the platform's `<module>.<action>` lower-case convention.

| Permission | Status | What it covers |
|---|---|---|
| `contentdesigner.read` | exists | Open a design, see the canvas and outputs, run checks |
| `contentdesigner.arrange` | exists (scoped) | Change the arrangement: move, hide and style blocks; Properties |
| `contentdesigner.templates` | exists | The Templates and Library panes; save as a template |
| `contentdesigner.publish` | exists (scoped) | Publish and unpublish |
| `contentdesigner.structure` | **new** | Add and remove regions and blocks; the Structure pane can edit; the Blocks palette |
| `contentdesigner.views` | **new** | Fork, Link and Re-sync views; the views board |
| `contentdesigner.source` | **new** | The Outputs (HTML), JSON-LD and Formats/Displays panes; "Save to display draft" |
| `contentdesigner.layouts.manage` | **new** | Set the tenant's default workspace per role |
| `ads.place` | **new, in the Ads module** | The Ad slots pane and placing ad blocks (`ads.settings` already exists for the policy) |

### Default workspace per role

The role is mapped to a set of grants. Shifts roles and tenant grants already give these, so no new role model is needed.

| Pane | Writer | Editor (desk) | Designer | Admin |
|---|:-:|:-:|:-:|:-:|
| Canvas (document) | ● focus | ● | ● | ● |
| Contents / values | ● left | ● left | ○ hidden in strip | ○ |
| Checklist (Problems, simplified) | ● right | — | — | — |
| Problems (full) | — | ● bottom | ● bottom | ● |
| Properties | content only | ● right | ● right | ● |
| AI assistant | ● right | ● right | ○ | ○ |
| SEO | ● right | ● right | ○ | ○ |
| Structure | — | ● left (move only) | ● left | ● |
| Blocks palette | inline "Add block" | ○ | ● left tab | ● |
| History / revisions | ○ | ● | ● | ● |
| Workflow | ○ | ● bottom | ○ | ● |
| Activity / notes | ● | ● | ○ | ● |
| Views board, Compare | — | ○ | ● document | ● |
| Ad slots | — | ○ (read) | ● | ● |
| Outputs, JSON-LD, Formats | — | — | ● bottom | ● |
| Templates / Library | — | ○ | ● | ● |
| Layout manager | — | — | — | ● |

Key: ● open; ○ available, but folded into a side strip; — not offered (the permission is missing, or it is not useful for the role).

### Saving layouts per user

- **Saving.** The dock emits a `layout` event with JSON after each change, and the Studio already has `serialize()` and `load()`. Bridge them to `IUserPreferences`:
  - module `contentdesigner`, key `studio.layout/{workspace}`;
  - debounced by about 1 s;
  - a layout must fit in 16 KiB, which these do (about 2 KiB);
  - localStorage stays as the offline fallback.
- **Tenant defaults** per role live in the Content Designer's settings, edited with `contentdesigner.layouts.manage`. They need their own small store: preferences are per user, not per tenant.
- **No more key bumps.** On load, panes in the catalog that are missing from the saved layout are added to their declared `Area` with `addPanel`. Saved panes that are no longer offered are dropped. A new pane then shows up without resetting anyone's layout.

---

## 5. Design mockups

All four are drawn at 1440×900. The numbered yellow callouts explain the idea of each one.

### A: Workbench (one dock level, grouped toolbar with labels)

![A](mockups/a-workbench.png)

Structure, Blocks and Contents are on the left; the canvas in the middle; Properties, AI and SEO on the right; Problems, Outputs, JSON-LD, Activity and Workflow at the bottom. A status bar shows the state of each view.

- **Pros**
  - Closest to today, so the lowest migration cost.
  - The toolbar is grouped by task and has labels.
  - The view scope is visible in Properties ("This view · All web views · Display").
  - Ad slots are items in the structure tree.
  - Works for designers and admins.
- **Cons**
  - Still dense for writers.
  - Needs at least 1280 px for the labels; below that it falls back to icons only.

### B: Focus canvas (writer)

![B](mockups/b-focus.png)

There are no docks to manage. A rail of tasks (Write, Add, Media, AI, SEO, Notes) sits on the left. The large canvas has an inline "Add block" and a floating format bar. On the right are a "Ready to send" checklist with Fix links and one inspector. Layout and ads are locked and set by the desk's design.

- **Pros**
  - Very easy for writers.
  - Works on a laptop or tablet.
  - Problems read as tasks.
- **Cons**
  - Not a tool for designers; it has to be a second workspace, not a replacement.
  - Needs a checklist presenter on top of the existing checks.

### C: Views board (view independence first)

![C](mockups/c-views-board.png)

All four views are side by side, each with an own/linked badge. The toolbar has Copy from, Inherit from, Detach and Diff. On the left, a structure × views matrix shows which item appears in which view (● shown, ○ not shown, ◆ own settings). Properties has "Applies to" chips. Outputs lists each output's URL, size, JSON-LD and ads.

- **Pros**
  - Makes the V3 model understandable at a glance.
  - Catches mistakes such as an item missing on Mobile.
- **Cons**
  - Each frame is small, so detailed work still needs one view at a time.
  - It is heavy as the *only* layout.

### D: Ribbon and activity bar (role workspaces)

![D](mockups/d-ribbon.png)

There is an Office-style ribbon with task tabs: Home, Insert, Layout, Views, Ads, Review, Publish. On the left is a VS Code-style activity bar. The title bar has a workspace switch: Writer, Editor, Designer, Admin. The mockup shows the Ads tab with slot details and the AMP variant.

- **Pros**
  - Big icons with labels are the easiest to discover.
  - The role switch is explicit.
  - A natural home for the ads tools.
- **Cons**
  - The ribbon takes about 120 px of height.
  - It duplicates the dock panes.
  - It is the most work to build: MudTail has no ribbon component.

### Recommendation

Use **A as the base Studio for editors, designers and admins**, and **B as the Writer workspace**. Fold in two parts of C:

- the "Applies to" chips;
- the views board, as a document tab ("All views") next to the canvas.

From D, keep only the workspace switch and a Ctrl+K command search. Skip the ribbon.

---

## 6. Toolbar and icons

**Icon set: [Lucide](https://lucide.dev).**

- MudTail depends on `lucide ^1.70.0` (`src/MudTail/package.json:62`). It imports about 110 icons in `src/core/icons.js`, with `getIconSvg`, `registerIcons` and `hasIcon`.
- The Content Designer keeps its own copy of 22 Lucide SVGs (`Studio/StudioIcons.cs`), because MudTail's alias names (for example `dock`) differ from Lucide's names. A pane from another module whose icon is not in that list gets no icon.
- **Proposal:** use MudTail's `getIconSvg` with the real Lucide names, and register the extra icons once with `registerIcons`. Then remove `StudioIcons.cs`, so every module draws the same icons.

**The toolbar, grouped by task.**

- Show labels at 1280 px and wider; below that, show icons with tooltips.
- When there is not enough room, groups fold into a "⋯" overflow menu from the right: Window first, then Check.
- Tooltips use the pattern "Name (shortcut): why it is off", as the current `Tip()` does.

| Group | Command | Lucide icon | Label / tooltip | Key |
|---|---|---|---|---|
| Navigate | Back to designs | `arrow-left` (mirrored in RTL) | Designs | Alt+← |
| Edit | Undo / Redo | `undo-2` / `redo-2` | Undo / Redo | Ctrl+Z / Ctrl+Y |
| | Revert | `rotate-ccw` | Revert to saved | |
| | Copy style / paste style | `paintbrush` / `clipboard-paste` | Copy style | Ctrl+Alt+C/V |
| | Duplicate / delete block | `copy-plus` / `trash-2` | Duplicate / Remove from view | Ctrl+D / Del |
| Insert | Block | `square-plus` | Add block | / |
| | Region | `columns-3` | Add region | |
| | Ad slot | `megaphone` | Add ad slot | |
| | From template | `library` | Insert template | |
| View | Mobile / Tablet / Desktop / AMP | `smartphone` / `tablet` / `monitor` / `zap` | Mobile… (badge: linked `link-2` or own) | Alt+1…4 |
| | All views board | `columns-4` | All views | Alt+0 |
| | Fork / Link / Re-sync | `git-branch` / `link-2` / `git-compare` | Copy from… / Inherit from… / Compare with base | |
| | View options ▾ (hidden items, direction, culture, zoom) | `settings-2`, `eye`, `pilcrow-right`, `languages`, `zoom-in` | View options | |
| Check | Check | `circle-check` (badge with count) | Check all views | F8 |
| | Preview | `scan-eye` | Preview as reader | Ctrl+P |
| | Output | `file-code-2` | Show HTML output | |
| | JSON-LD | `braces` | Structured data | |
| Publish | History | `history` | Revisions | |
| | Save | `save` (dot when unsaved) | Save | Ctrl+S |
| | Publish / Publish again / Unpublish | `send` / `refresh-cw` / `eye-off` | Publish… | Ctrl+Shift+P |
| | Workflow | `workflow` | Workflow run | |
| Window | Layout ▾ (workspace, reset) | `layout-dashboard` | Layout: Designer | |
| | Focus / Full screen | `focus` / `maximize`/`minimize` | Fill the window / Full screen | Ctrl+Shift+F / F11 |
| | Command search | `search` | Commands | Ctrl+K |

**The canvas toolbar: Lucide icons replace the glyphs.**

| Today | Proposed |
|---|---|
| `×` back to block | `x` |
| **B** | `bold` |
| ⇤ ↔ ⇥ align | `align-left` / `align-center` / `align-right` (swapped in RTL) |
| width | `stretch-horizontal` / `move-horizontal` |
| ◉/◌ hide | `eye` / `eye-off` |
| ↺ clear | `eraser` |
| ⋯ | `ellipsis` |
| "All views" checkbox | removed; Properties gets the "Applies to" chips |
| tone / colors | `palette` opens a popover with the existing `ThemeTokenSelect` |

Pane tab icons: Structure `list-tree`, Blocks `shapes`, Contents `layers`, Properties `sliders-horizontal`, AI `sparkles`, SEO `search-check`, Problems `circle-alert`, Outputs `file-code-2`, JSON-LD `braces`, Activity `activity`, Workflow `workflow`, History `history`, Templates `library`, Ad slots `megaphone`, Views board `columns-4`.

---

## 7. A template library in the sidebar (your direction, 2026-12-11)

**The idea:** a Templates pane in the sidebar. When you select a field of the post, the pane shows **only that field's templates**. Each template is a card with a big image or skeleton that shows its format. You filter the cards, and apply one to the field. With nothing selected, the same pane shows templates for the **whole post**.

| E1: a field is selected | E2: nothing selected, so post templates |
|---|---|
| ![E1](mockups/e1-field-templates.png) | ![E2](mockups/e2-post-templates.png) |

### What a "template" already is in the code

| Scope | Existing concept | Where |
|---|---|---|
| **Field** | A DynamicFields **display** of the field, picked by key (`default`, `teaser`, `full-…`). A placement names the display it uses, and the canvas draws it with `<FieldDisplay>`. Displays replaced the old block templates (SEO wave 6b), and the migration moves any that are left. | `Studio/BlockDisplays.cs` (`BlockDisplayChoice`), `Studio/DisplayPromotion.cs`, DynamicFields displays |
| **Post** | `DocumentTemplate`: a saved design for a post kind (regions, placements, and each placement's display). It is applied from the Explorer pane's "Templates" section. | `Core/TemplateAggregate/DocumentTemplate.cs`, permission `contentdesigner.templates` |
| **Preview** | `StudioThumbs` renders a block alone through the page renderer and scales it down. It is a live render, never a stored picture. | `Studio/StudioThumbs.cs` |

So the library needs **no new storage model**. It is a new way to browse and apply things that already exist.

### Behaviour

1. **Scope follows the selection.**
   - Select a field on the canvas, in Structure or in Contents, and the pane shows the displays of that field's key.
   - A breadcrumb (Post › main › Lead image) lets you move up a level. "Post" switches to post templates.
   - Selecting a region could later list region templates. That is out of scope for now.
2. **Cards with big previews.** Each card shows the field's **real value** rendered through that display, using `StudioThumbs` and `RenderMapping.Preview`.
   - When the field has no value yet, the card shows a **skeleton** that DynamicFields generates from the display tree: grey bars for text, a box for an image.
   - Admins may attach a curated preview image to a display (a new optional `preview` asset on the display) for the tenant's showcase templates.
   - Post template cards are skeletons of the whole page, with ad slots striped.
3. **Filters.** You can filter by:
   - a text search;
   - In use;
   - who made it: Tenant, Starter or Mine;
   - "Fits *view*" (the display has a tree for that view);
   - "AMP-ready" (the display has an AMP tree or an AMP renderer);
   - for post templates, tags such as long read, breaking or with ads. Tags are a new small `tags[]` on `DocumentTemplate`.

   The filter state is remembered per user in `IUserPreferences`.
4. **Preview, then apply.**
   - Hovering or focusing a card draws it on the canvas as a dashed "Preview · not applied" ghost.
   - **Apply to this field** sets `placement.Display` in the current view. **All views** sets it in every view (with V3, in the views Linked to it).
   - For the post, **Apply to post** opens a short confirmation listing which views it applies to and the template each field will get, then applies everything as **one undo step**. Content never changes.
5. **Save.**
   - "Save current look as template…" promotes the placement's overrides into a display draft. This reuses `DisplayPromotion`, whose drafts are already reviewed in DynamicFields.
   - "Save this post's design as template" creates a `DocumentTemplate`. It needs `contentdesigner.templates`.
6. **Permissions.**
   - Writers see the pane, read only, if their workspace shows it.
   - Applying a field template needs `contentdesigner.arrange`.
   - Saving templates needs `contentdesigner.templates`.
   - Editing displays stays in DynamicFields.

### Options

| | **T1: one context-aware Templates pane** (E1 + E2) | T2: a template picker inside Properties | T3: a separate Template Gallery page |
|---|---|---|---|
| Fits your direction | Yes: a sidebar, scoped to the selected field | Partly: a small dropdown with no big previews | No: you leave the Studio |
| Big previews | Yes | No | Yes |
| Cost | M: the pane, a skeleton generator in DynamicFields, a ghost preview on the canvas | S | M |

**Recommendation: T1.**

- Properties keeps a one-line "Template: … (library icon)" row that opens the pane.
- The current Explorer "Templates" section and the floating "Add existing content" library stay as they are. Their job is adding contents, not changing a format.
- This pane replaces the Blocks/Toolbox tab as the **first tab of the left sidebar** in the Designer and Editor workspaces (§4).

---

## Follow-ups found during the research (not done here)

1. **Bug:** node overrides are not in server-rendered or published HTML, because `RenderPlacement` has no `Nodes` field (§1.10).
2. **Environment:** the running Arabic newsroom demo cannot load `Module.ContentDesigner` (`soft.square.net.DynamicFields.Rendering` is missing).
3. Layout persistence through `IUserPreferences`, with merging of new panes (§4). This is small, useful on its own, and works with any of the designs.

---

## Decisions for you

The recommended option is listed first each time.

1. **Which design?**
   - **A + B** (Workbench for editors, designers and admins; Focus canvas for writers, plus C's chips and board tab). *Recommended.*
   - A only.
   - C as the main layout.
   - D, the ribbon.
2. **View model?**
   - **V3**: separate views with Linked/Own copy-on-write; one output per view; JSON-LD in every `<head>`; dynamic serving. *Recommended.*
   - V1: keep one responsive page and only make edits clearer.
   - V2: four designs with no inheritance.
3. **Ads approach?**
   - **A2**: an Ad slot block contributed by the Ads Server's client package, with an AMP variant (`amp-ad` / `amp-sticky-ad`); section rules still fill in-article slots. *Recommended.*
   - A1: rules only, with a Studio preview.
   - A3: a DynamicFields Ad kind.
4. **Role layouts?**
   - **The four workspaces and the new permissions in §4**, saved per user in `IUserPreferences`, with tenant defaults managed by `contentdesigner.layouts.manage`. *Recommended.*
   - Hide panes by permission only, with no workspaces.
   - Keep one layout for everyone.
5. **Icons:** move the Content Designer to MudTail's `getIconSvg` with Lucide names and remove `StudioIcons.cs`? **Yes** (recommended) / keep the local copy.
6. **Template library (§7)?**
   - **T1**: one Templates pane in the sidebar that follows the selection (field → that field's displays; nothing selected → post templates), with big live or skeleton previews, filters, a ghost preview, and Apply to this view or all views. *Recommended.*
   - T2: a picker inside Properties.
   - T3: a separate gallery page.
7. **Template previews?**
   - **A live render of the field's own value, with a generated skeleton when it is empty**, plus an optional curated image per display. *Recommended.*
   - Curated images only.
   - Skeletons only.

## Browser checks

- [S6: browser check of the Studio layout work (S1–S5)](s6-browser-check/README.md): four defects fixed (duplicate i18n key, Ctrl+K crash in WASM, toolbar clipping, workspace literal); open follow-ups ranked inside.
