# New Studio layout and role workspaces: plan

Status: plan, nothing built. Date: 2026-12-11. Base: `origin/main` after the template library (L1p–L4) and the independent views (V1–V5, #104–#108).

This is the next phase of the [Studio UX research](README.md). It builds report decisions 1, 4 and 5, which you answered on 2026-12-11:

| Decision | Your answer |
|---|---|
| 1. Which design? | **A + B**: the Workbench for editors, designers and admins; the Focus canvas as the Writer workspace. From C, only the «يطبَّق على» chips (done in V4) and a views-board document tab. From D, only the workspace switch and Ctrl+K command search. No ribbon. |
| 4. Role layouts? | **Four workspaces** (Writer, Editor, Designer, Admin), the new permissions in README §4, saved per user in `IUserPreferences`, tenant defaults managed with `contentdesigner.layouts.manage`. |
| 5. Icons? | **Yes**: MudTail's `getIconSvg` with real Lucide names; remove `StudioIcons.cs`. |

Already settled earlier and kept here: **Arabic and RTL are the default** (Arabic strings first, RTL layout, Arabic-Indic digits, browser checks in Arabic RTL first), and the old and new Studios live side by side in **one codebase with a switch** (tenant setting plus per-user toggle, a new route; no long-lived branch).

Not in this phase: ads slots (decision 3, A2) and the template-library follow-ups O1–O9. The Ad slots pane and `ads.place` wait for the Ads module work; the workspace table leaves the pane out until then.

## What exists today (checked against `main`)

- Panes are contributed with `[DockPanel(id, title, component) { ForStudio, ForContext, Area, Document, Permissions }]` (Platform, `ShellAttributes.cs`). **`Permissions` already exists** on every shell contribution, so a pane can already be hidden by permission without a Platform change. If the check turns out to run per tenant only, a scoped right (a unit or a press) stays enforced by the session; a visible pane can still be read-only.
- The Studio has a nested Designer dock (Canvas, Outputs, Compare inside it), `serialize()` and `load()` for layouts, and a layout key that has to be bumped when panes change.
- `Studio/StudioIcons.cs` holds 22 local Lucide SVGs.
- `IUserPreferences` exists in the Platform (module and key, 16 KiB per value).
- The views model and its Studio tabs (V1, V4) are merged. The Templates pane (L3) is a DockPanel on the left.

## Module boundaries

The same rule as the earlier phases: the modules talk through gateway HTTP clients, events, lookups and registered dialogs.

- Everything here is in the **Content Designer** (CD) except one possible **Platform** change for the shared layout store (see S1).
- The permissions are `contentdesigner.*` and live in CD's permission seed. Other modules' panes (Workflow, AI, SEO) are shown or hidden by **their own** `Permissions` on their `[DockPanel]`; the workspace only says which panes open by default, never what a user may do. A pane a user lacks the right for is simply not offered, whatever the workspace says.
- Workspace defaults name panes by their dock id (strings), never by referencing another module's types.
- The new permissions are granted by CD's own seed, to the roles that hold `contentdesigner.arrange` today (see "Permissions" below). No other module checks a CD permission.

## Design

### One dock level

- The nested Designer dock goes away. **Canvas** becomes a document tab; **Outputs** and **Compare** too. **Properties**, **Blocks** and **Structure** become ordinary panes.
- MudTail's dock keeps groups, splits, auto-hide, maximize and `addPanel`. MudTail's floating windows stay for dialogs (Diff, Import, Re-sync).
- A new document tab, **All views** (the views board of mockup C): the four views side by side with their Own/Linked badges, and a structure × views matrix (● shown, ○ not shown, ◆ own settings). It reads the V1 model and calls the V1 fork, link and re-sync endpoints; it adds no server code.

### Workspaces

A workspace is a named default layout: which panes open, where (`Area`), and the toolbar's folding. There are four, and a "Layout: …" menu in the toolbar switches between them (D's workspace switch). The Workbench (mockup A) is the layout for Editor, Designer and Admin; the **Writer** workspace is the Focus canvas (mockup B).

| Pane | Writer | Editor | Designer | Admin |
|---|:-:|:-:|:-:|:-:|
| Canvas (document) | ● focus | ● | ● | ● |
| Contents / values | ● left | ● left | ○ | ○ |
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
| Outputs, JSON-LD, Formats | — | — | ● bottom | ● |
| Templates / Library | — | ○ | ● | ● |
| Layout manager | — | — | — | ● |

● open; ○ available, folded into a side strip; — not offered. (The Ad slots row from the report is left out until the Ads module adds `ads.place`.)

**The Writer workspace (Focus canvas)** is not just a layout: it needs
- a **task rail** on the start side (Write, Add, Media, AI, SEO, Notes);
- an **inline "Add block"** and a floating format bar on the canvas;
- a **"Ready to send" checklist** that presents the existing Problems as tasks with «أصلِحها» (Fix) links that jump to the item. It is a presenter over the checks the Studio already runs, not a second set of checks;
- layout and ads locked (the arrangement is the desk's), without hiding the content.

### Choosing the role

The workspace is picked from the grants the user already has, with no new role model:
- `contentdesigner.layouts.manage` and `contentdesigner.source` → offered Admin;
- `contentdesigner.views` or `contentdesigner.structure` → offered Designer;
- `contentdesigner.arrange` → offered Editor;
- otherwise (`read` only, or content edit) → Writer.

The default is the highest one the user is offered; the user can pick any lower one from the menu. The tenant default per role can override the built-in layout (see "Layouts").

### Permissions

| Permission | Status | What it covers |
|---|---|---|
| `contentdesigner.read`, `.arrange`, `.templates`, `.publish` | exist | as today |
| `contentdesigner.structure` | **new** | add and remove regions and blocks; Structure can edit; the Blocks palette |
| `contentdesigner.views` | **new** | fork, link and re-sync views (V4 commands); the All views board |
| `contentdesigner.source` | **new** | Outputs (HTML), JSON-LD and Formats/Displays panes; "Save to display draft" |
| `contentdesigner.layouts.manage` | **new** | set the tenant's default workspace per role |

Seeding: `structure` and `views` go to every role that holds `contentdesigner.arrange` today, and `source` and `layouts.manage` to the admin role, so **nobody loses a command they have now** (the views commands from V4 and the Outputs pane are open to arrangers today). Tightening is a tenant decision made later, not part of this phase. The Studio's commands check the new rights; the server endpoints check them too (the V1 fork/link/re-sync endpoints and the output endpoints get the `views` and `source` checks).

### Layouts: per user, per tenant

- **Per user.** The dock emits its layout JSON after each change (debounced about 1 s); bridge it to `IUserPreferences`, module `contentdesigner`, key `studio.layout/{workspace}`; localStorage stays as the offline fallback. About 2 KiB each, inside the 16 KiB limit.
- **Per tenant.** Defaults per role live in a small CD setting edited with `contentdesigner.layouts.manage` (preferences are per user, so a tenant default needs its own store). A **Layout manager** pane (Admin) edits it: pick a role, arrange, "Save as the tenant default".
- **Reset** goes back to the tenant default for the role, then to the built-in one, never to a hard-coded one.
- **No more key bumps.** On load, panes in the catalog that the saved layout lacks are added to their declared `Area` with `addPanel`; saved panes no longer offered are dropped. A new pane then appears without resetting anyone's layout. This is the report's follow-up 3 and is useful on its own.

### Toolbar and icons

- The toolbar is grouped by task (Navigate, Edit, Insert, View, Check, Publish, Window) as in README §6, with **labels at 1280 px and wider** and icons with tooltips below. When it does not fit, groups fold into a "⋯" menu from the end: Window first, then Check. Tooltips keep the "Name (shortcut): why it is off" pattern.
- **Ctrl+K command search** lists every toolbar command and the view commands, filtered by permission, Arabic folding in the search (the same `FoldArabic` the lookups use).
- **Lucide icons.** Use MudTail's `getIconSvg` with the real Lucide names from README §6, register the icons MudTail lacks once with `registerIcons`, and **remove `StudioIcons.cs`** so every module draws the same icons. The canvas toolbar's glyphs (`×`, **B**, `⇤ ↔ ⇥`, `◉/◌`, `↺`, `⋯`) become Lucide icons; the alignment icons swap in RTL, and `arrow-left` mirrors. The «All views» checkbox is already replaced by the «يطبَّق على» chips (V4). Pane tab icons as in README §6.
- Any pane from another module whose icon MudTail does not know gets a neutral default instead of no icon.

### The switch: two Studios, one codebase

- A **tenant setting** "New Studio" (off, on, default for new users) and a **per-user toggle** in the Studio's own menu. The new Studio is a **new route** next to the classic one; the classic Studio's route and behavior do not change.
- Both Studios use the same panes (the DockPanels), the same server and the same data. Only the shell around them differs: the new one has the single dock level, workspaces, the grouped toolbar and Ctrl+K; the classic one keeps what it has today. Anything built in a pane (the Templates pane, the view tabs and chips) shows up in both.
- Opening a design from a list goes to the Studio the user's toggle selects. A "Switch to the classic Studio" link stays visible in the new one for at least one release.
- The classic Studio is not removed in this phase. Removing it is a later decision after the new one has been used.

## Phases

Every phase is Arabic RTL first (strings in `ar.json`, then `en.json`), with bUnit tests, and ends with green CI. Nothing is merged or tagged without you saying so.

| Phase | Where | What | Depends on |
|---|---|---|---|
| **S1** | CD | **Foundations.** The new permissions, their seed, and their checks (Studio commands and the V1 fork/link/re-sync and output endpoints). The tenant "New Studio" setting, the per-user toggle, and the new route that opens the **existing** Studio shell unchanged (the switch exists but both routes look the same). Layout persistence: bridge `serialize()`/`load()` to `IUserPreferences` with localStorage fallback, and the "add missing panes, drop removed ones" merge (replacing key bumps) for the new route. The OpenAPI document and generated client regenerate. | none |
| **S2** | CD | **Lucide icons.** Move to MudTail's `getIconSvg`, register the missing icons once, remove `StudioIcons.cs`, convert the canvas toolbar glyphs, swap alignment icons in RTL, neutral default for unknown icons. Applies to both Studios (it is the shared icon source). | none |
| **S3** | CD | **The new shell.** One dock level (Canvas, Outputs, Compare as document tabs; Properties, Blocks, Structure as panes), the grouped toolbar with labels and the "⋯" folding, the "Layout: …" menu, the **Workbench** layout for Editor, Designer and Admin, workspace picking from grants, pane `Permissions`, Ctrl+K command search with Arabic folding. Runs only on the new route. | S1, S2 |
| **S4** | CD | **The Writer workspace (Focus canvas).** The task rail, inline "Add block", the floating format bar, the "Ready to send" checklist presenter over the existing checks (with Fix links), layout and ads locked. | S3 |
| **S5** | CD | **All views board and Layout manager.** The All views document tab (frames, badges, structure × views matrix; fork/link/re-sync through the V1 endpoints) and the Layout manager pane with the tenant defaults store. | S3 |
| **S6** | CD + samples | **Browser check.** Arabic RTL first, then English; 1440, 1280, 1024 and 390 px; all four workspaces through Impersonation («العمل باسم عضو آخر»), not sign-out and sign-in; the switch both ways; layouts surviving a reload and a new pane appearing without a reset; the classic Studio unchanged; the template library and the view tabs working in both Studios; keyboard (Ctrl+K, Alt+1…4, Alt+0, F8). A report as `docs/research/studio-ux/s6-browser-check/README.md`. | S4, S5 |

**Order.** S1 and S2 run in parallel (they touch different files: permissions, settings, preferences and routing vs. icons). S3 follows both. S4 and S5 run in parallel after S3 (different panes). S6 last. Where two sessions would touch the same Studio file, one of them waits; `Studio/ViewTabs.razor` and the shell file are the likely collisions.

## Open questions

These are small; the recommended answer is first and is what I will use unless you say otherwise.

1. **Where do the new permissions go to at first?** Every role that has `contentdesigner.arrange` today (recommended: nobody loses a command), or only admins and designers (stricter, but it removes commands from editors now).
2. **Default for the "New Studio" setting:** off for existing tenants and on for new ones (recommended), or on for everyone from the first release.
3. **Writer's layout lock:** layout and ads are locked and shown read-only (recommended), or hidden entirely.

## What I am not deciding here

- The ads slots (A2) and the `ads.place` permission: a separate plan after this phase, in the Ads module.
- Removing the classic Studio.
- The template library follow-ups O1–O9 and the views follow-ups F5 and F6 (the AMP validator run and Readers live). They are small and can run next to any phase above.

Related: [the report](README.md), [the template library plan](template-library-plan.md), and the independent views plan (`views-plan.md` on the branch `docs/studio-ux-research`).

## Outcome

Written after S8 (2026-12-11). The plan was built in eight phases; the numbers are the pull requests.

| Phase | What | PR |
|---|---|---|
| S1 | Permissions, the «New Studio» switch, layout persistence | #111 |
| S2 | Lucide icons through MudTail, `StudioIcons` removed | #110 |
| S3 | The new shell: one dock, workspaces, grouped toolbar, Ctrl+K | #112 |
| S4 | The Writer workspace (Focus canvas) | #113 |
| S5 | The All views board, the Layout manager, tenant layout defaults | #114 |
| S6 | Browser check report and four small fixes | #115 |
| S7 | The defects the S6 check left open | #116 |
| S8 | The gaps: the Writer format bar, the workspace pick, a real-app check (`s6-browser-check/s8-gaps.md`) | this change |

The plan itself (this file) was PR #109. Per the three open questions: new permissions started with every role that holds `contentdesigner.arrange`; the tenant setting is `off` / `on` / `new-users`; the Writer's layout and ads are read-only.

**What was left out.** The ads slots and the `ads.place` permission (a separate plan in the Ads module); removing the classic Studio (it stays, one click away, and a tenant can keep it as the default); the template library follow-ups O1 to O9 and the views follow-ups F5 and F6; removing a mark with the Writer's format bar (marks are only added there; the editor dialog removes them); the Link command in the format bar (it opens the editor).

**Known gaps** (details and ranks in `s8-gaps.md`): at 390 px the mobile canvas frame overflows its pane; preferences are not saved while acting as another member, so layouts and the studio choice cannot be tried that way (and the Studio shows them as saved); the task rail counts an empty summary as done; Check and Add block show English schema labels in Arabic; the refused-add path of «Add block» is covered by unit tests only.
