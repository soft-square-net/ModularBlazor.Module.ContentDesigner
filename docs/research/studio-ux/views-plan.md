# Independent views: build plan

Status: **plan, chosen on 2026-12-11. Not built yet.** This plan builds option **V3** from §2 of the [research report](README.md): separate views with copy-on-write. It comes after the [template library](template-library-plan.md), which is finished.

Three rules from earlier decisions apply throughout:

- **Arabic and right-to-left (RTL) first.** New text is written in Arabic first, the Studio opens in RTL, and browser checks run in Arabic RTL first.
- **Modules stay separate.** Modules talk only through HTTP clients over the gateway, events, lookups and registered dialogs.
  - The Content Designer renders pages; it does not decide which device is asking.
  - Site serves pages to browsers, so it picks the view.
- **One codebase, a switch.** The data and rendering changes land in the Studio's shared core, so both today's Studio and the new one get them.

## What changes for the user

- Each view (Mobile, Tablet, Desktop, AMP) can be **Linked** or have its **Own** copy.
  - A **Linked** view follows its base view live.
  - An **Own** view keeps its own structure and style. It remembers which base it was copied from and that base's version at the time.
- **One edit rule.** An edit changes the view you are in and every view Linked to it.
  - Today's hidden rule, that structure edits reach all web views, goes away.
  - The Properties pane shows the views an edit reaches as chips («يطبَّق على»).
- **Commands on the view tabs.** Each is one undo step.
  - **نسخ مستقل (Fork):** a Linked view becomes Own.
  - **ربط (Link):** the view drops its own copy and follows its base again.
  - **مزامنة (Re-sync):** a 3-way diff of the base version the view was copied from, the current base and the view. You apply only the parts you pick.
- **Content stays shared.** Text, values and the post document stay one per post. Only the arrangement and style can differ between views.
- **Published pages.** Every view that has its own copy gets its own HTML page, and every page has the JSON-LD in its `<head>`. The site sends each visitor's device the page for its view.

## Data model: `DesignViews` schema 2

```jsonc
{
  "schema": 2,
  "views": {
    "mobile":  { "mode": "own",    "regions": [...], "placements": [...] },
    "tablet":  { "mode": "linked", "base": "mobile" },
    "desktop": { "mode": "own",    "base": "mobile", "baseVersion": "d7c1…", "regions": [...], "placements": [...] },
    "amp":     { "mode": "own",    "base": "mobile", "baseVersion": "a90e…", "regions": [...], "placements": [...] }
  },
  "format": null
}
```

- **`baseVersion`** is a content hash of the base view's regions and placements. Re-sync compares against it.
- **Rules,** checked by `DesignRules`:
  - There are no cycles.
  - A Linked view has no regions of its own.
  - An Own view's `base` must exist.
  - AMP may be Linked only to a view whose blocks are all AMP-ready, or the check reports it.
- **A new design check, a warning:** "Mobile is missing a block that Desktop shows". Google indexes the mobile page first.

## Migration (lazy, idempotent, in the style of `PageColors.Migrate`)

- A view with `InheritsFrom: X` becomes `{ mode: linked, base: X }`.
- A view with its own design becomes `{ mode: own, base: mobile, baseVersion: hash(today's Mobile) }`. Mobile itself becomes `own` with no base.
- **Where it runs:** on read, on saving a draft, when restoring a revision, and when importing a design file. Design files move to `FormatVersion 2`, and version 1 files are upgraded on import.
- **The published HTML does not change after migration.** Today's web views share one structure. The renderer keeps emitting today's single responsive page while the three web views are Linked to one base, or share one structure (see V2).
- **API: `inheritsFrom` stays readable for one release** (decision 3). It is written alongside `mode` and `base`, and it is removed in the release after.

## Phases

One PR per repository per phase. CI must be green before review. Nothing is merged, tagged or released without you.

### V0: contract (docs only, this PR)

This plan and the open questions at the end.

### V1: Content Designer core (`Module.ContentDesigner`, server and Core)

1. **Model.** Add a `ViewMode` (Linked or Own), plus `Base` and `BaseVersion` on `ViewDesign`, and `Schema = 2` on `DesignViews`. `DesignViews.Resolve` follows `base` for Linked views.
2. **Migrator.** A `ViewsMigration.Migrate(DesignViews)` that is idempotent. It is called on read, save, restore and import.
3. **Edit rule.** `DesignEditor` applies an edit to the view and to every view Linked to it, and nowhere else. The old "structure goes to all web views" branch is removed.
4. **Commands.** `ForkView`, `LinkView` and `ResyncView(parts)` as design operations. Each one is a revision and a single undo step.
5. **Diff and rules.** `DesignDiff` and `DesignRules` understand the modes, and the Mobile-missing-block warning is added.
6. **API.** The DTOs gain `mode`, `base` and `baseVersion`, and `inheritsFrom` is kept for one release. Then update the OpenAPI document and regenerate the client.
7. **Tests:**
   - the migrator, on every existing fixture, run twice;
   - the edit rule;
   - fork, link and re-sync;
   - restoring an old revision;
   - a version 1 design file import;
   - the four database providers, if any column changes. None is expected, because the design JSON is stored as is.

### V2: Rendering and publishing (`Module.ContentDesigner`)

Depends on V1.

1. **`PageRenderer.RenderViewAsync(view)`** renders one full HTML document per distinct output.
   - Every document gets the same `PageHead`: OG, hreflang, canonical, and JSON-LD built once through `FieldsApi.BuildJsonLdAsync`, with the same `@id` and `mainEntityOfPage`.
   - AMP keeps `rel=amphtml` and its canonical link.
2. **Responsive shortcut.** When Mobile, Tablet and Desktop are Linked to one base, or have the same structure, render today's single responsive page (`ResponsiveMerge`). This way migrated posts publish the same bytes as today.
3. **Fix the `RenderPlacement.Nodes` gap.** Node overrides must reach the published HTML, which today they never do.
4. **Render endpoint.** `GET /render/{publicId}?view=mobile|tablet|desktop` (with `culture` as today). `/amp` stays as it is.
   - Without `view`, it answers as today: the responsive page, or Desktop when the views differ.
   - The response carries `X-Design-Outputs: mobile,desktop` (the distinct web outputs), so a caller knows whether it needs to vary by device.
5. **Cache key.** The render cache key gains `view`.
6. **Publishing.**
   - `PublishDesignHandler` renders and checks every distinct output: `AmpChecker` for AMP, and the JSON-LD check on each output.
   - Problems are reported per view, using `DesignProblem.view`, which already exists.
   - Elsa's `design` publish check reads them as it does today.
7. **Event.** `contentdesigner.design-published.v1` gains an optional `outputs` list. The change is additive, so existing subscribers (Site, Readers) keep working.
8. **Tests:**
   - golden HTML for each view and for the shortcut;
   - JSON-LD present in the head of every output;
   - the `Nodes` fix;
   - `X-Design-Outputs`;
   - publish checks reported per view.

### V3: Serving (`Module.Site`; `Module.Readers`)

Depends on V2.

1. **Site picks the view** in its own request pipeline. The Content Designer never sees the browser.
   - It reads `Sec-CH-UA-Mobile`, sends `Accept-CH: Sec-CH-UA-Mobile, Sec-CH-UA-Platform` and `Vary: User-Agent, Sec-CH-UA-Mobile`, and falls back to the user agent, then to Desktop.
   - It calls `ContentSiteSource.GetViewAsync(publicId, culture, view)` with the new `view`. This goes through its existing client and the gateway.
2. **One URL** (decision 2). The page address stays the same for every device: dynamic serving.
   - The canonical link is the same URL, and AMP keeps `/amp/{publicId}/{slug}`.
   - Site's output cache varies by the chosen view.
   - When the post has one web output (`X-Design-Outputs`), Site does not add `Vary`, so CDNs keep a single copy.
3. **Readers.** The reader app is mobile, so its `PublicSideHttp` asks for `view=mobile`.
4. **Tests:**
   - view selection from client hints, from the user agent, and the default;
   - `Vary` present or absent as the outputs require;
   - cache variation.

### V4: Studio (`Module.ContentDesigner`, client)

Depends on V1. It can run alongside V2 and V3.

1. **View tabs show their mode**, using Lucide icons:
   - `link` for Linked, `git-fork` for Own;
   - a dot when the base has changed since `baseVersion`.

   The tabs mirror in RTL.
2. **Commands** in the tab menu and the toolbar:
   - «نسخ مستقل» (Fork), with «انسخ من…» to choose the base;
   - «ربط بـ…» (Link), which asks for confirmation because it drops the copy;
   - «مزامنة مع الأساس» (Re-sync).

   Each one is a single undo step.
3. **Re-sync window.** A Content Designer dialog registered as `Module.ContentDesigner/resync-view`, built on the existing `RevisionCompare` and `RevisionDiffWindow`. It shows the 3-way diff with a checkbox for each change. Text is Arabic first and the window opens in RTL.
4. **«يطبَّق على» chips** in Properties. They show which views the edit reaches. Clicking a Linked view's chip offers to fork it.
5. **The template library pane** uses the same rule. «كل العروض» means every view that is not Own; Own views are listed and need an explicit choice.
6. **Tests (bUnit):** the tab states, the commands with undo, the chips, and the re-sync selection.

### V5: Browser and output check

Depends on V2, V3 and V4.

- **Studio.** Check in Arabic RTL, light and dark, at 1366 px and 1920 px, then in English LTR:
  - fork Desktop and change its structure;
  - check that Mobile is untouched;
  - change the base and see the re-sync dot;
  - re-sync part of the change;
  - link the view back;
  - undo each step.
- **Published pages.** Request the same URL as mobile and as desktop, using device emulation and client hints. Check that:
  - the pages differ;
  - each has JSON-LD in its `<head>`;
  - `Vary` is set;
  - AMP still passes the AMP validator;
  - a migrated post serves exactly the bytes it served before.
- Screenshots and a report go into the PR.

## Order, repositories and size

| Phase | Repo | Depends on | Size |
|---|---|---|---|
| V0 | ContentDesigner (docs) | — | S |
| V1 | ContentDesigner (Core, server, API) | V0 | M–L |
| V2 | ContentDesigner (rendering, publish) | V1 | M |
| V1a | Ai (`ComposeCalls` reads `mode`/`base`) | V1 contract | S |
| V3 | Site, Readers | V2 (contract only: `?view=`, `X-Design-Outputs`) | S–M |
| V4 | ContentDesigner (Studio) | V1 | M |
| V5 | All of the above | V2, V3, V4 | S–M |

V2 and V4 can run at the same time after V1, in separate worktrees, because V2 changes the renderer and V4 changes the Studio. V3 can start as soon as V2's endpoint contract is fixed.

## Open questions for you

In each question, the recommended option comes first.

1. **The base view for new posts.**
   - *Recommended:* Mobile is the base, and Tablet, Desktop and AMP are Linked to it. This is today's starter, and Google indexes the mobile page first.
   - *Alternative:* Desktop is the base and Mobile is Linked ("start from Desktop, then diverge").
2. **How the views are served.**
   - *Recommended:* the same URL for every device (dynamic serving with `Vary`).
   - *Alternative:* separate mobile URLs (`m.`), which need cross-annotations and double the URLs.
3. **The old API field `inheritsFrom`.**
   - *Recommended:* keep it readable for one release, then remove it.
   - *Alternative:* remove it now. Module.Ai reads it today (`ComposeCalls.cs`, to follow a view to its base when composing), so removing it now would also need a Module.Ai change in the same release.

## Other modules touched

- **Module.Ai.** `ComposeCalls` reads `inheritsFrom` from the design JSON to find the view a design is shown from. It moves to `mode` and `base` in a small PR alongside V1. While `inheritsFrom` stays readable, nothing breaks in between.
