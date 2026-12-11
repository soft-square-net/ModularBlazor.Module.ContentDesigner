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

   The search runs over the `ar` and `en` titles, the description, the tags and the display key. Lookups do the search on the server, in the module that owns the data (see below). So the folding goes into the Platform's lookup engine, as an option on `SearchOn`: it compares a folded form of the text with a folded form of the query. Every module's lookups then get Arabic search, not only this pane. A client-side helper, `ArabicFold` in Platform `Abstractions`, uses the same rules to highlight the matched text.
7. **Testing order.** Every browser check runs in this order:
   1. Arabic RTL, light, 1366 px;
   2. Arabic RTL, dark;
   3. Arabic RTL, 1920 px;
   4. English LTR.

   Screenshots go in the PR.

## Module boundaries: clients, lookups and dialogs

The library spans two modules. Each one keeps its own data, permissions and screens, and they talk only through the Platform's contracts. Neither references the other's types, endpoints or database.

| Who owns it | What | How the other module uses it |
|---|---|---|
| DynamicFields | Field templates (displays): their data, metadata, drafts, the right to create them, and its own dialogs | Lookup `dynamicfields.displays` (already registered), dialogs by id, the shared `DynamicFields.Rendering` package |
| Content Designer | Post templates (`DocumentTemplate`), the post's design, applying a template, the Studio pane | Lookup `contentdesigner.templates` (already registered), dialogs by id |
| Platform | The lookup engine (including Arabic folding), `IModuleDialogs`, `ILookupService`, `IUserPreferences`, the dock | — |

Rules for this work:

1. **Lists come from lookups, not from a second API.**
   - The pane reads both lists through `ILookupService`. Field templates come from `dynamicfields.displays`, filtered by field; post templates come from `contentdesigner.templates`, filtered by post kind.
   - Each owner adds what the cards need to its own lookup, as `Columns(...)` and `FilterOn(...)`: tags, views, `ampReady`, origin, preview URL and published. The text is Arabic first, as `dynamicfields.displays` already does.
   - The CD server never proxies the list. Requests go through the gateway, with the user's token and language, to the module that owns the data.
2. **Actions on another module's data go through that module's dialogs.** The Studio opens them by id with `IModuleDialogs.ShowAsync`, and the owning module checks its own permission. Parameters and results are JSON, so the modules share no types.
3. **Server-to-server calls use the existing typed client.** The CD server reads a display's tree through its `IDisplaysApi` port, which is implemented over the gateway with the DynamicFields contracts package. A dry run needs this; no new channel is added.
4. **Shared code is limited to contract packages.** These are `DynamicFields.Contracts` (DTOs) and `DynamicFields.Rendering`, which already draws the canvas and gains the skeleton renderer. The CD does not reference DynamicFields' application or infrastructure code.
5. **Each module declares its own pickers**, through `ClientDialogAttribute.Provides`. Other modules (NewsRoom, Site, Elsa forms) can then pick a template without knowing who provides it.

### Dialogs registered

| Dialog id | Module | Provides | Opened by | Permission (checked by the owner) |
|---|---|---|---|---|
| `Module.DynamicFields/pick-display` | DynamicFields | `picker:display` | Any module; the CD Properties «القالب» row when the dock pane is hidden | `dynamicfields.read` |
| `Module.DynamicFields/save-display-draft` | DynamicFields | `editor:display-draft` | Studio «احفظ الشكل الحالي قالبًا…» (it passes the field, the tree and suggested Arabic/English titles) | `dynamicfields.displays.draft` (new; see decision 3) |
| `Module.DynamicFields/field-preview` | DynamicFields | — (exists) | The card's ⋯ menu: «معاينة كبيرة» | exists |
| `Module.ContentDesigner/pick-post-template` | Content Designer | `picker:post-template` | NewsRoom's "new post" screen, other modules | `contentdesigner.read` |
| `Module.ContentDesigner/apply-post-template` | Content Designer | — | The Studio's post apply (a window built from the dry run) | `contentdesigner.arrange` |
| `Module.ContentDesigner/save-post-template` | Content Designer | — | Studio «احفظ تصميم المنشور قالبًا» | `contentdesigner.templates` |

All dialog titles and labels are in Arabic first and open in RTL. The new picker capabilities `picker:display` and `picker:post-template` take `PickerParameters` and close with a `PickerResult`, like the other pickers. Each owning module documents what its picker expects. For example, the field key goes in `Values[0]` or in a documented extra parameter.

### Lookups registered or extended

| Lookup | Owner | Change |
|---|---|---|
| `dynamicfields.displays` | DynamicFields | Add filters `field`, `tags`, `views`, `ampReady` and `origin`. Add columns `tags`, `views`, `ampReady`, `origin`, `previewUrl` and `published`. Turn on Arabic folding on the title search. |
| `dynamicfields.display-tags` | DynamicFields | New. Lists the tags used on displays; feeds the tag chips and `FilterOn(tags, valueLookup: …)`. |
| `contentdesigner.templates` | Content Designer | Add filters `postKind`, `tags` and `origin`. Add columns `tags`, `description` and `previewUrl`. Turn on Arabic folding. |
| `contentdesigner.template-tags` | Content Designer | New. Lists the tags used on post templates. |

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
2. **Lookups.**
   - Extend `dynamicfields.displays` and add `dynamicfields.display-tags`, as in the lookups table above. This is how the pane lists field templates.
   - `GET /api/dynamicfields/fields/{field}/displays` gains the same fields as optional properties of `DisplaySummaryDto`. This serves the CD server's `IDisplaysApi` client; old clients ignore the new properties.
3. **Dialogs.**
   - Add `Module.DynamicFields/pick-display` (`picker:display`) and `Module.DynamicFields/save-display-draft` (`editor:display-draft`), both Arabic first.
   - The save dialog takes the field, the display tree and suggested titles; the user edits the titles, tags and description. It creates the draft under DynamicFields' own rules and closes with the new display key.
4. **Permission `dynamicfields.displays.draft`** (new), to create a display draft without the right to publish it.
   - For decision 3, the default roles that hold `contentdesigner.arrange` also get this permission in their seed: Designer and Desk editor. DynamicFields never checks a Content Designer permission.
5. **Skeleton renderer.** `DynamicFields.Rendering` gets a skeleton renderer that walks a display tree and draws placeholder nodes. Text nodes become bars, assets become boxes with the asset's aspect ratio, and containers keep their layout.
   - It takes `culture` and `dir`, and uses Arabic sample text by default.
   - It runs in the browser, with no server call.
6. **Builder.** The display builder gets fields for the description, tags and preview image, with Arabic first.
7. **Tests:**
   - the lookup returns the new columns and filters (checked with the existing `RecordingLookupBuilder`);
   - Arabic folding finds «صوره» for «صورة»;
   - the dialogs refuse a user without the permission;
   - skeletons are snapshot-tested in RTL and LTR;
   - an Arabic title wins when the UI is Arabic.
8. Publish a DynamicFields package version (Contracts and Rendering) and bump it in the Content Designer.

### L1p: Platform (`ModularBlazor.Platform`), alongside L1

1. **Arabic folding in the lookup engine.**
   - Add `SearchOn(..., fold: LookupFold.Arabic)`, or a per-lookup `.FoldArabic()`. Both the query and the column are folded in SQL by nested `REPLACE` calls that EF can translate on the four providers.
   - If a provider cannot run this fast enough, the module can store a folded shadow column instead.
2. **`ArabicFold`** in `Abstractions`, using the same rules, for highlighting matches in the client.
3. **Picker capabilities.** Add `PickerCapabilities.Display` and `PickerCapabilities.PostTemplate` (constants only; the modules provide the dialogs).
4. **Tests** for every provider's translation (SQLite in unit tests, plus the existing provider checks) and an update to the docs page "Lookups".

### L2: Content Designer backend (`Module.ContentDesigner`)

1. **`DocumentTemplate`** gains `Tags[]`, `Description{ar,en}` and `PreviewAssetId?`. This needs EF migrations for the four providers (SQL Server, PostgreSQL, MySQL, Oracle), with Arabic-safe column types (`nvarchar` / `text`).
2. **Lookups.** Extend `contentdesigner.templates` and add `contentdesigner.template-tags`, as in the lookups table above. The pane lists post templates through these lookups only.
3. **Dry run.** `POST …/posts/{id}/design/apply-template?dryRun=true` returns which views the template would change and the display each field would get. The confirmation step shows this; the Studio's apply uses the same code as an edit, so the result is one undo step.
   - The dry run reads display trees through the existing `IDisplaysApi` client, never DynamicFields' database.
4. **Dialogs.** Add `Module.ContentDesigner/pick-post-template` (`picker:post-template`), `apply-post-template` and `save-post-template`, as in the dialogs table above.
5. **Permissions.** The Content Designer gets no new permissions:
   - `contentdesigner.arrange` to apply;
   - `contentdesigner.templates` to save or delete post templates.

   Saving a field's look belongs to DynamicFields (L1, item 4). The Content Designer only opens DynamicFields' dialog for it.

### L3: Studio pane (`Module.ContentDesigner`, client)

1. **The pane.** `Panels/TemplateLibraryPanel.razor`, declared with `[DockPanel("templates", Area = start, Order = 0, Icon = "library")]` for the Studio. Its title is «القوالب».
   - Add a `"library"` icon (Lucide) to the icon list.
   - When the pane is missing from a saved layout, it is added there without bumping the layout key. This is the merge rule in §4 of the report.
2. **Scope.** The scope follows `StudioSession.Target`, with a breadcrumb (المنشور › region › field) to move up.
3. **Cards.**
   - The lists come from `ILookupService.SearchAsync` on `dynamicfields.displays` (field scope) or `contentdesigner.templates` (post scope), with the filter chips sent as `LookupFilter`s. The pane pages through them 20 at a time.
   - Live cards use `StudioThumbs` and `RenderMapping.Preview` with the display key.
   - Empty fields use the L1 skeleton renderer; post templates use page skeletons.
   - Cards render lazily, when they scroll into view, with at most 4 at a time.
4. **Filters.**
   - The chips are: الكل، المستخدم، المؤسسة، الأساسية، قوالبي، يناسب *العرض*، جاهز لـ AMP.
   - Tag chips come from the `*-tags` lookups. The search box uses the lookup's folded search.
   - The filter state is saved in `IUserPreferences` (`contentdesigner` / `studio.templates.filters`).
5. **Ghost preview.** On hover or keyboard focus, the session sets a temporary display override that is not recorded for undo and is drawn dashed («معاينة · لم تُطبَّق»). It is cleared when the pointer leaves, on Esc, or on Apply.
6. **Apply.**
   - «طبّق على هذا الحقل» applies to this view; «كل العروض» applies to all views. Each is one undo step.
   - The post apply opens `Module.ContentDesigner/apply-post-template` as a window built from the dry run.
7. **Save.**
   - «احفظ الشكل الحالي قالبًا…» opens `Module.DynamicFields/save-display-draft` with `IModuleDialogs`. The button shows only when `IsAvailable` returns true, which means the user's catalog has that dialog and the user holds its permission. The new key it returns is applied to the field. Today's `DisplayPromotion` code moves out of the CD's direct DynamicFields calls into this dialog.
   - «احفظ تصميم المنشور قالبًا» opens `Module.ContentDesigner/save-post-template`.
8. **Properties.** The Properties pane gets a «القالب» row. It opens the library scoped to the selected field, or the `picker:display` dialog when the pane is closed.
9. **Accessibility.**
   - The cards are a `listbox` with arrow keys mirrored in RTL.
   - Enter applies to this view; Shift+Enter applies to all views.
   - Each card has an `aria-label` made of its title, origin and views.
10. **Tests:** bUnit tests with a fake `ILookupService` and `IModuleDialogs`. They cover:
    - the scope switch;
    - filters becoming `LookupFilter`s;
    - the ghost preview not touching undo;
    - apply being one undo step;
    - the save button hidden when the DynamicFields dialog is not available.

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
| L1p | Platform (lookup folding, picker constants) | L0 | S |
| L1 | DynamicFields | L0; L1p for folding | M |
| L2 | ContentDesigner (server) | L0; L1p for folding | S–M |
| L3 | ContentDesigner (Studio) | L1 package, L2 | M–L |
| L4 | ContentDesigner + MudTail (Platform) if needed | L3 | S–M |

L1p, L1 and L2 can run at the same time, in separate sessions with separate worktrees. L1 and L2 can register their lookups without folding first, then turn folding on once the Platform package with L1p is out.

## Decisions (2026-12-11)

1. **Default culture:** every tenant defaults to `ar`, and so to RTL, unless the tenant changes `contentdesigner.studio.defaultCulture`. The Studio uses the tenant default when a post has no culture of its own.
2. **Digits:** when the Studio's UI is Arabic, its own screens show Arabic-Indic digits (٠١٢٣٤٥٦٧٨٩). This covers counts, sizes, dates and the "١٢ قالبًا" counter. Published pages keep the tenant's own setting.
3. **Saving field templates:** anyone with `contentdesigner.arrange` on the post may save a field's current look as a template, which is a display draft. This is open to more people than saving post templates, which still needs `contentdesigner.templates`.
   - To keep the modules separate, DynamicFields does not check the Content Designer's permission. It adds its own `dynamicfields.displays.draft` permission, and the default roles that hold `contentdesigner.arrange` get it in their seed.
