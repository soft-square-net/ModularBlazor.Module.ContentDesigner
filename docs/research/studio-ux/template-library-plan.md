# Template library: build plan

Status: **plan, approved to plan on 2026-12-11. Not built yet.** This plan builds §7 of the [research report](README.md), option T1 with live previews and skeleton previews.

Two decisions shape the whole plan:

- **Arabic and right-to-left (RTL) are the designer's default.** Every screen, string, preview and test is done in Arabic RTL first. English and left-to-right (LTR) come second.
- **Two Studios, one codebase, a switch.** The library is a normal dock pane that the Studio declares. So it ships in today's Studio ("Classic") first, and the new Studio reuses it unchanged. The library is **not** built on a separate branch.

![Arabic RTL mockup](mockups/e3-field-templates-ar.png)

## What gets built

| Scope | Selection | The pane shows | Apply does |
|---|---|---|---|
| Field | A block or value on the canvas, in Structure or in Contents | That field's DynamicFields displays, as large cards | Sets `placement.Display` in this view, or in all views (one undo step) |
| Post | Nothing selected, or "المنشور" in the breadcrumb | The post kind's `DocumentTemplate`s, as skeleton cards of the whole page | Confirms which views it applies to and the template each field gets, then applies everything (one undo step) |

The rest of the behaviour follows §7 of the report:

- filters, remembered per user;
- a dashed ghost preview on the canvas, drawn on hover or focus;
- "Save current look as template" (a display draft, through the existing `DisplayPromotion`);
- "Save this post's design as template" (a `DocumentTemplate`).

## Arabic and RTL by default: requirements for every phase

1. **The Studio opens in RTL.**
   - Today the Studio takes its direction from the post (`StudioSession.Direction ??= Document.Direction`; `RenderModel.DirectionOf(culture)`). When a post has no culture or direction, it falls back to LTR.
   - Add a tenant setting `contentdesigner.studio.defaultCulture`, defaulting to `ar`. The Studio's direction then defaults to `rtl`.
   - The fallback order becomes: the post's own value, then the tenant default, then `ar`/`rtl`.
2. **The chrome mirrors.**
   - In RTL the library pane sits on the **right**: the dock's "start" area.
   - All new CSS uses logical properties only (`inline-start`/`end`, `margin-inline`, `inset-inline`), with no `left` or `right`.
   - MudDock's handling of RTL (splitters, drop zones, auto-hide strips, flyouts) gets checked in phase L4. Any fix goes to MudTail.
3. **Icons with a direction are flipped:** back, chevrons, undo and redo (the existing `cd-flip`). Alignment commands are named **start / center / end**, never left / right.
4. **Text is Arabic first.**
   - Every new string goes into `i18n/ar.json` and is written in Arabic first, then English.
   - Display titles already come as `{ar, en}` (`DisplayInfo.Title`). The pane shows `ar` first and falls back to `en`, then to the key.
   - Template descriptions and tags are also `{ar, en}`.
   - Numbers in the Arabic UI use Arabic-Indic digits (١٢٣), through one formatting helper (decision 2).
5. **Previews are Arabic too.**
   - Cards and the ghost preview render with the post's culture, direction and the theme's Arabic font. So skeletons mirror automatically: text bars sit at the start, and images keep their side.
   - When a field is empty, the skeleton uses Arabic sample text, for example «عنوان الخبر هنا».
6. **Arabic search.** The filter box ignores the differences between these forms:
   - أ / إ / آ / ا
   - ة / ه
   - ى / ي
   - ؤ / ئ (folded to و / ي)
   - diacritics (tashkeel) and tatweel (ـ)

   The search runs over the `ar` and `en` titles, the description, the tags and the display key. A small shared helper, `ArabicFold`, does this. It goes in Platform `Abstractions` if no such helper exists there yet; otherwise the existing one is reused.
7. **Testing order.** Every browser check runs in this order:
   1. Arabic RTL, light, 1366 px;
   2. Arabic RTL, dark;
   3. Arabic RTL, 1920 px;
   4. English LTR.

   Screenshots go in the PR.

## Phases

The plan follows the usual flow: one PR per repository per phase, CI green before review, never merged without you.

### L0: contract (docs only, this PR)

- This plan, plus the item model below, agreed with you.
- **Library item** (client view model; no new storage):

```jsonc
{
  "scope": "field" | "post",
  "key": "side-by-side",            // display key, or DocumentTemplate id
  "field": "image.lead",            // field scope only
  "title": { "ar": "جنبًا إلى جنب", "en": "Side by side" },
  "description": { "ar": "…", "en": "…" },
  "origin": "starter" | "tenant" | "mine",
  "tags": ["long-read"],
  "views": ["mobile","tablet","desktop","amp"],   // devices the display has a tree for
  "ampReady": true,
  "preview": { "assetId": null },   // an optional curated image
  "published": true                  // false = a draft the user may see
}
```

### L1: DynamicFields (`Module.DynamicFields`)

1. **Display metadata.** Displays get optional `description{ar,en}`, `tags[]`, `previewAssetId`, and an `origin` that is derived, not stored: starter, tenant, or created by the current user.
   - These are stored in the display document. The existing display revisions version them, so no new table is needed.
2. **Display list.** `GET /api/dynamicfields/fields/{field}/displays` returns the new fields, plus `views[]` (which device trees exist) and `ampReady`.
   - The change is additive: `DisplaySummaryDto` gains optional properties, and old clients ignore them.
3. **Skeleton renderer.** `DynamicFields.Rendering` gets a skeleton renderer that walks a display tree and draws placeholder nodes. Text nodes become bars, assets become boxes with the asset's aspect ratio, and containers keep their layout.
   - It takes `culture` and `dir`, and uses Arabic sample text by default.
   - It runs in the browser, with no server call.
4. **Builder.** The display builder gets fields for the description, tags and preview image, with Arabic first.
5. **Tests:**
   - the list endpoint returns the new fields;
   - skeletons are snapshot-tested in RTL and LTR;
   - an Arabic title wins when the UI is Arabic.
6. Publish a DynamicFields package version and bump it in the Content Designer.

### L2: Content Designer backend (`Module.ContentDesigner`)

1. **`DocumentTemplate`** gains `Tags[]`, `Description{ar,en}` and `PreviewAssetId?`. This needs EF migrations for the four providers (SQL Server, PostgreSQL, MySQL, Oracle), with Arabic-safe column types (`nvarchar` / `text`).
2. **Template list.** The endpoint that lists templates for a post kind returns them, and filters by tag server-side for large tenants.
3. **Dry run.** `POST …/posts/{id}/design/apply-template?dryRun=true` returns which views the template would change and the display each field would get. The confirmation step shows this; the Studio's apply uses the same code as an edit, so the result is one undo step.
4. **Permissions.** No new permissions:
   - `contentdesigner.arrange` to apply;
   - `contentdesigner.templates` to save or delete post templates;
   - `contentdesigner.arrange` also lets someone save a field's look as a display draft (decision 3). The Content Designer sends the draft to DynamicFields for the user, so DynamicFields must accept a draft created this way from a user who holds only `arrange`. This is checked and, if needed, added in L1. Publishing a draft display stays a DynamicFields right.

### L3: Studio pane (`Module.ContentDesigner`, client)

1. **The pane.** `Panels/TemplateLibraryPanel.razor`, declared with `[DockPanel("templates", Area = start, Order = 0, Icon = "library")]` for the Studio. Its title is «القوالب».
   - Add a `"library"` icon (Lucide) to the icon list.
   - When the pane is missing from a saved layout, it is added there without bumping the layout key. This is the merge rule in §4 of the report.
2. **Scope.** The scope follows `StudioSession.Target`, with a breadcrumb (المنشور › region › field) to move up.
3. **Cards.**
   - Live cards use `StudioThumbs` and `RenderMapping.Preview` with the display key.
   - Empty fields use the L1 skeleton renderer; post templates use page skeletons.
   - Cards render lazily, when they scroll into view, with at most 4 at a time.
4. **Filters.** The chips are: الكل، المستخدم، المؤسسة، الأساسية، قوالبي، يناسب *العرض*، جاهز لـ AMP, plus tags, plus the `ArabicFold` search.
   - The filter state is saved in `IUserPreferences` (`contentdesigner` / `studio.templates.filters`).
5. **Ghost preview.** On hover or keyboard focus, the session sets a temporary display override that is not recorded for undo and is drawn dashed («معاينة · لم تُطبَّق»). It is cleared when the pointer leaves, on Esc, or on Apply.
6. **Apply.**
   - «طبّق على هذا الحقل» applies to this view; «كل العروض» applies to all views. Each is one undo step.
   - The post apply opens a confirmation window (a `MudWindow`) built from the dry run.
7. **Save.** «احفظ الشكل الحالي قالبًا…» goes through `DisplayPromotion`. «احفظ تصميم المنشور قالبًا» calls the `DocumentTemplate` create endpoint.
8. **Properties.** The Properties pane gets a «القالب» row that opens the library, scoped to the selected field.
9. **Accessibility.**
   - The cards are a `listbox` with arrow keys mirrored in RTL.
   - Enter applies to this view; Shift+Enter applies to all views.
   - Each card has an `aria-label` made of its title, origin and views.
10. **Tests:** bUnit tests for the scope switch, the filters (including the Arabic folding cases), the ghost preview not touching undo, and apply being one undo step.

### L4: Browser check and RTL fixes

- Run the Studio playground in Arabic RTL in light and dark, at 1366 px and 1920 px, then in English LTR. Switch demo users with Impersonation ("Act as"), never by signing out and in. Check:
  - selecting a field and then the post;
  - filtering in Arabic;
  - the hover preview;
  - applying to one view and to all views;
  - undo;
  - saving both kinds of template;
  - an AMP view card;
  - a writer who has only `contentdesigner.read`.
- Fix any MudDock RTL gaps found in MudTail (a Platform PR) and any CSS issues in the Content Designer.
- Screenshots and a report go into the PR.

## Order, repositories and size

| Phase | Repo | Depends on | Size |
|---|---|---|---|
| L0 | ContentDesigner (docs) | — | S |
| L1 | DynamicFields | L0 | M |
| L2 | ContentDesigner (server) | L0 (can run alongside L1) | S–M |
| L3 | ContentDesigner (Studio) | L1 package, L2 | M–L |
| L4 | ContentDesigner + MudTail (Platform) if needed | L3 | S–M |

L1 and L2 can run at the same time, in separate sessions with separate worktrees.

## Decisions (2026-12-11)

1. **Default culture:** every tenant defaults to `ar`, and so to RTL, unless the tenant changes `contentdesigner.studio.defaultCulture`. The Studio uses the tenant default when a post has no culture of its own.
2. **Digits:** when the Studio's UI is Arabic, its own screens show Arabic-Indic digits (٠١٢٣٤٥٦٧٨٩). This covers counts, sizes, dates and the "١٢ قالبًا" counter. Published pages keep the tenant's own setting.
3. **Saving field templates:** anyone with `contentdesigner.arrange` on the post may save a field's current look as a template, which is a display draft. This is open to more people than saving post templates, which still needs `contentdesigner.templates`.
