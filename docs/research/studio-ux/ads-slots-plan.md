# Ad slots in designs: build plan (approach A2)

Status: **plan, written on 2026-12-11. Not built yet.** This plan builds option **A2** from §3 of the [research report](README.md) (decision 3 there): an **Ad slot block** that a designer places in a view of a post's design. It follows the [Studio layout plan](studio-layout-plan.md) (S1–S8, merged), which left the Ad slots pane and the `ads.place` permission for this work, and it uses the independent views model (Linked / Own; the views plan, V1–V5, is merged in the code, see `ViewDesign.Mode` and the [V5 browser check](v5-browser-check/README.md)).

It is a **docs-only** change. Every claim about today's code cites the file it was checked in.

Rules that apply to every phase (from earlier decisions):

- **Arabic and right-to-left (RTL) first.** New text is written in Arabic first, the Studio opens in RTL, and browser checks run in Arabic RTL first (see [template-library-plan.md](template-library-plan.md)).
- **Modules stay separate.** Modules talk only through HTTP clients over the gateway, events, lookups and registered dialogs. **The Content Designer (CD) does not reference the Ads module's code**, and the Ads module does not reference CD types.
- **Ads module naming:** everything is `ModularBlazor.Modules.Ads.<Name>` (repository, projects, package ids, namespaces).
- **One PR per repository per phase.** CI green before review; nothing is merged, tagged or released without you.

## Decisions already made

| # | Decision | Source |
|---|---|---|
| 1 | Ads are placed with **A2: a block in a design**, not an Ad DynamicField kind (A3) and not rules only (A1). | [README §3](README.md), decision 3 |
| 2 | Section rules still apply where a design places nothing (`InArticleEvery`, `InArticleMax`, section off). | README §3 |
| 3 | The per-post switch stays the Ads Server's **ads-off posts** list (`AdsOffPost`); no field kind is added for it. | README §3; `Core/AdsOff/AdsOffPost.cs` |
| 4 | The authoring pieces (toolbox entry, "Ad slots" pane, permission `ads.place`) come from the **Ads module's client side**, so CD never references ads. | README §3 |
| 5 | Each view places or omits its own slots (Mobile, Tablet, Desktop, AMP), using the Linked / Own model. | README §3; `ViewDesign.Mode` |
| 6 | Writers see the layout and ad slots **locked and read-only**, not hidden. | Studio layout plan, S4 (`Studio/WriterLock.cs`) |
| 7 | The video break editor is an **admin page of the Ads module**, not part of CD. The Video block only references an ad plan by id. | README §3 |
| 8 | AMP ads (`amp-ad` with RTC to our Prebid Server) are phase **G5** of the Ads work. Nothing is built. | README §3 |
| 9 | Self-served and network ads, GAM with AdSense backfill, Prebid with a self-hosted Prebid Server, per-country floors, TCF consent tool (Google Privacy and messaging), Arabic/RTL first, about 8 M page views a month, rules per section. | Decisions of 2026-12-09 |
| 10 | Permission names are `<module>.<action>` in lower case; `ads.place` is new and belongs to the Ads module (`ads.settings` already exists for the policy). | README §4 |

## What exists today (checked in the code)

### Content Designer (`main` at `8e9ef4b`)

- **Blocks that a design holds itself are `block:{id}` parts** with a *template* and JSON *data*: `Placement.Block` is a `BlockPart(Template, Data)` (`src/WebApi.Modules.ContentDesigner.Core/Designs/ViewDesign.cs`). Today there is exactly one template, `related-links`.
  - **The template list is closed, in three places:** `BlockCatalog.Templates` (`src/ContentDesigner.Rendering/Model/BlockCatalog.cs`, with the data check), `BlockPart.Templates` (Core, a second copy), and the renderer `TemplateView.razor`, which tests `Node.Template == BlockCatalog.RelatedLinks`. The Studio's insert operation calls `BlockCatalog.Check` (`Studio/Handles/StudioHandle.cs`, `Insert`), and `ResponsiveMerge` skips a block whose template is not in the catalog (`ResponsiveMerge.cs`, `BlockCatalog.IsTemplate`).
  - **This changes the A2 text in the README.** It says the renderer is "registered through `BlockRendererRegistry.With(...)`". That registry maps a *DynamicFields field key* (`block.image`, …) to a component (`BlockRenderers.cs`); it does not handle design-held `block:` parts. So an ad block cannot be added with `With(...)`. Phase **A2-1** opens the block catalog instead (see "Design", item 1).
- A block is **one thing in every view**: `ResponsiveMerge` takes the block's data from the first view that has it and only the look differs per view. Placements are per view (`ViewDesign.Placements`), and each view is `Own` or `Linked` (`ViewDesign.Mode`, `Base`, `BaseVersion`; schema 2 is on `main`).
- **The Writer's lock already targets ads:** `WriterLock.AdSlots = ".cd-canvas [data-ad-slot], .cd-canvas [data-block-type=\"ad\"]"` (`Studio/WriterLock.cs`), covered by `WriterWorkspaceTests`. `RenderMapping` writes `data-block-type` from the block's template, so an `ad-slot` template would be `data-block-type="ad-slot"`, which the selector does **not** match. The renderer therefore must put `data-ad-slot` on the node (or S4's selector gets `ad-slot`). Plan: both.
- **Panes** are declared with `[assembly: DockPanel(id, title, component) { ForStudio, ForContext, Area, Icon, Order, Permissions }]` (`Studio/StudioPanels.cs`). `Permissions` is an "any of" list: the Output pane lists `contentdesigner.source` and `contentdesigner.read` so readers keep it. The README already reserves the icon `megaphone` for Ad slots and "Ad slot" in the toolbar.
- **Checks** live in `DesignRules` (Core, pure, with a `Codes` class: `block-template`, `amp-renderer`, `mobile-missing`, …) and are reported per view as `DesignProblem(View, Severity, Code, Path, Message)`. An error blocks publication; a warning does not.
- **Rights.** Edits are checked on the CD server with `access.HasPermissionAsync(permission, scopes, ct)` (`UseCases/Designs/DesignRights.cs`), which takes any permission string. So the server can check `ads.place` without referencing the Ads module, once the Ads module declares it.
- **Readers** asks CD for `view=mobile` pages (`v5-browser-check/README.md`, "Readers"), so ad markers in a CD page also reach the reader app.

### Ads Server (`soft-square-net/ModularBlazor.Modules.Ads.Server`, `main` at `639e31b`, G1 and G2 merged)

- **Settings** are one versioned document per tenant (`Core/Settings/AdsSettings.cs`): `SlotType{Code, Kind, AdUnit, Sizes per min-width, Reserve{Mobile, Desktop}}`, a closed `SlotKinds` set (`top-banner`, `in-article`, `mobile-anchor`), `SectionRule{Section, Off, Slots, InArticleEvery=4, InArticleMax=3}`, tiers, floors, labels, `Lazy`, `Prebid`. Starter settings hold the three slot types and one default section rule `*`.
- **Public contract** `GET /api/ads/public/page?post=&section=&lang=` returns `PageConfig{enabled, gpt, cmp, label, targeting, slots[], prebid?}` (`Core/Pages/PageConfig.cs`, `PageConfigBuilder.Build`). `SlotConfig` is `{id, type, adUnit, sizes[], reserve, after?, closable?}`. A page without ads gets a 404 problem whose detail starts `No ads: ` (off, not configured, section off, **post off**, no slots). Anonymous; cached 60 s (`Web/Public/PublicEndpoints.cs`).
- **Permissions** (`UseCases/AdsPermissions.cs`): `ads.settings`, `ads.posts`, `ads.reports`. There is no `ads.place`.
- **Projects:** `Core`, `UseCases`, `Infrastructure`, `Web`, `Client` (the generated API client), `Admin` (the Blazor admin pages, English and Arabic, logical CSS only). There is no designer-side project yet.
- **Lab:** `playground/` is an Aspire AppHost with PostgreSQL, the identity service, one WebApi and the Blazor client; the tenants `acme` and `globex`; the module's permissions are granted in the playground. It uses the platform lab's ports (identity 5090, API 5080, client 5070), so it cannot run next to another lab (`README.md`, "Developing").

### Site (`Module.Site`, `main`)

- `AdsInjection.Apply(html, ads, designed, pluginUrl, nonce)` (`src/WebApi.Modules.Site.UseCases/Pages/AdsInjection.cs`) works on **finished HTML**: in-article after the `after`-th `<p>` of the first `<article>` (never after the last paragraph, never two slots after one paragraph), top-banner after `</h1>` (own page) or after the breadcrumb `nav.site-crumbs` (designed page), the anchor before `</body>`. In `<head>` it adds the inert `#mud-ads-config` JSON, Google's consent tag, and MudTail's ads plugin as a module script. The nonce goes on every `<script>` and the page gets the strict nonce CSP (`Csp(...)`). Slot types Site does not know are skipped.
- It runs only for the post page, **not for AMP** (`SitePages.cs`, call at `AdsInjection.Apply(html, adsPage, designed: ownArticle is null, …)`; the AMP route is separate).
- **Fail open:** `SiteAds.PageAsync` returns no ads when the Ads Server is absent or failing (`Ads/SiteAds.cs`), caches the answer, and keeps the last good answer for a failing Ads Server.

### MudTail ads plugin (Platform, `src/MudTail/src/ads/`)

- `runtime.js` turns `<div class="mud-ad" data-mud="ad-slot" data-ad-id="…">` into an ad: it finds the slot by `data-ad-id` in the config, sets `--mud-ad-reserve` from `reserveHeight(slot, width)`, labels it (`data-ad-label`), waits for consent, loads GPT once, runs the optional Prebid auction, and fires `ad:empty` and friends. The mobile anchor is phone-only, at most 30 % of the screen's height, and closable. `styles.js` gives `.mud-ad` `min-block-size: reserve + label`, and collapses it on `data-state="empty|failed|off|closed"`.
- The plugin reads **only the config and the element's `data-ad-id`**. So any slot id that the config lists works; the plugin does not care who put the placeholder in the page.

### Not built

AMP ads (G5), video plans (M3), house ads (G3), anything in CD or DynamicFields that places an ad.

## Module boundaries

| Who owns it | What | How the other side uses it |
|---|---|---|
| **Content Designer** | The `ad-slot` **block template**: its data shape and check, the web renderer, the AMP renderer, the marker markup, the generic design checks, the per-view placement (the design JSON), the Writer's lock, the Outputs column. The pane contribution point and the block contribution point. | Ads' client package plugs into the contribution points. The server asks the platform whether the user holds `ads.place`. |
| **Ads module** | Slot types and their kinds, sizes and reserved heights; the policy (limits, section rules, ads-off posts, floors, consent); the `ads.place` permission; the **authoring UI** (the "Ad slots" pane, the block's property editor and toolbox entry) in a new client project; the public page config. | CD never calls the Ads module's code. The authoring UI reads slot types from the Ads module's own API (through the gateway). |
| **Site** | Reads the finished HTML, finds the markers, asks the Ads Server for the config, writes the final placeholders, the head and the CSP. | Talks to the Ads Server over the existing `IAdsSource` client. |
| **Platform / MudTail** | The ads plugin and its CSS (a `rail` style and the reserved-height variables, A2-5). | — |

**Placement lives in the design, not in the Ads Server.** The Ads Server stores no per-post placement. Reasons: the design already has revisions, one undo step per edit, Linked / Own views, template save and apply, design export and import, and a per-view diff; a second store would need all of that again and could disagree with the design.

## Design

### 1. The `ad-slot` block (CD-owned)

A placement in a view whose `block` is `{ template: "ad-slot", data }` (CD, `Core` + `Rendering`):

```jsonc
{
  "part": "block:ad-slot-3",
  "regionId": "main",
  "order": 2,
  "block": {
    "template": "ad-slot",
    "data": {
      "slot": "top-banner",                    // an Ads slot type code: ^[a-z0-9][a-z0-9-]{0,39}$
      "kind": "top-banner",                    // snapshot of the slot type's kind: top-banner | in-article | mobile-anchor | rail | between
      "after": null,                           // in-article only: show after this paragraph of the body, 1–50
      "reserve": { "mobile": 100, "desktop": 250 },   // snapshot in px, 0–1000: for the canvas and the Writer's view only
      "amp": { "size": [320, 50] }             // optional: the one size an AMP page asks for (used from G5)
    }
  }
}
```

- **CD checks only the shape** (`BlockCatalog.Check`-style: known keys, ranges, at most 2 KB). It never calls the Ads module. The snapshots (`kind`, `reserve`, `amp.size`) are written by the Ads package's editor; the Ads Server's config is the truth at publish and page time, and the snapshot is what the canvas and the Writer see.
- **The block id is the marker id.** `block:ad-slot-3` gives the marker id `ad-slot-3`, unique in a view. A design file keeps it.
- **The same data is in every view that has the part** (a block is one thing in every view); an Own view may place, move or remove it, and may hold other ad blocks.

**Markup CD writes** (web page, in the region's order; one markup for the web, no script, no style attribute):

```html
<div class="cd-ad" data-ad-slot="top-banner" data-ad-kind="top-banner" data-ad-place="ad-slot-3"
     data-ad-after="4" data-block-type="ad-slot"></div>
```

This marker is the **contract between CD and Site**: `data-ad-slot` (slot type code), `data-ad-kind`, `data-ad-place` (unique id), optional `data-ad-after`. It is documented in CD's docs and is not an Ads type. With no JavaScript, nothing loads and the empty div has no height, so a page without ads (or with Site's ads off) looks as today.

**AMP.** In the AMP view the renderer emits **nothing** until phase G5 (the block is "left out", as `BlockRendererRegistry.Resolve` does for a renderer without an AMP variant). `AmpChecker` stays green. CD reports a warning (below).

### 2. Opening the block catalog (A2-1)

`BlockCatalog` becomes a registry with the existing `related-links` as its first entry, so a new template needs one registration, not edits in three files:

```csharp
// ContentDesigner.Rendering
public sealed record BlockTemplate(string Id, Func<JsonElement, (JsonElement? Data, string Reason)> Check,
    Type Component, Type? AmpComponent, string? RequiredPermission = null, string? Category = null);
```

`BlockPart.Templates` (the second copy) goes away. The built-in templates are `related-links` and `ad-slot`. `RequiredPermission` is a **string**: `"ads.place"` for `ad-slot`. It is checked by the CD server on every operation that creates, changes, moves or removes such a block (below).

The Studio side also gets a **contribution point** for the Ads package: a small attribute or service in CD's client contracts, `StudioBlockContribution(templateId, title, icon, editorComponent, permissions)`, which adds a toolbox entry and the Properties editor for the block. Which package carries this contract is an open question (O9).

### 3. The authoring UI (Ads module, new client project)

A new project `ModularBlazor.Modules.Ads.Server.Designer` (sibling of `…Admin`, same repo; see O7) with:

- **The pane «مساحات الإعلانات» (Ad slots)**, `[assembly: DockPanel("adslots", "Ad slots", typeof(AdSlotsPanel)) { ForStudio = "contentdesigner", ForContext = ["content.post"], Area = "right", Icon = "megaphone", Permissions = ["ads.place", "contentdesigner.read"] }]`.
  - Lists the slot blocks of the **current view**: a row per slot with the Arabic kind name, size, position (region or «بعد الفقرة ٤»), and whether the view is Own or Linked.
  - With `ads.place`: «أضف مساحة», change the slot type, change `after`, move up and down, remove; the buttons are disabled with a reason on a Linked view («هذا العرض مرتبط بـ… — انسخه أولًا») with a one-click fork when the user also holds `contentdesigner.views`.
  - Without `ads.place` (a desk editor with `contentdesigner.read`): the same list, read-only.
  - Shows the Ads policy next to the list: «٣ من ٦ مساحات في هذا العرض», and which kinds the section's rule already provides.
- **The toolbox entry** «مساحة إعلان» (icon `megaphone`) and the **Properties editor** for the selected ad block: slot type, `after`, AMP size; fields are `dir="auto"`, logical CSS only, Arabic strings first in `i18n/ar.json`.
- **A slot-type read endpoint** in the Ads Server (below). The pane reads it through the Ads generated client (`ModularBlazor.Modules.Ads.Server.Client`), never through CD.

### 4. Ads Server changes

1. **Permission** `ads.place` in `AdsPermissions` ("Place ad slots in post designs: the Ad slots pane and the Ad slot block"). `All` lists it, so activation passes.
2. **Slot types** get `Placeable` (bool). Existing starter types: `top-banner`, `mobile-anchor` placeable; `in-article` placeable (with `after`). Existing saved settings migrate lazily (missing → `true` for the three G1 kinds), the same way the settings document already tolerates new fields (`AdsSettingsJson`). Two new kinds in `SlotKinds`: **`rail`** (a desktop sticky rectangle, e.g. 300×250 and 300×600, reserve 600) and **`between`** (a rectangle between two blocks). Both are new starter slot types; Site's rule injection ignores them (they are placed-only).
3. **Endpoint** `GET /api/ads/placement/slot-types` (`ads.place` or `ads.settings`): `[{ code, kind, adUnit, sizes[], reserve, placeable, ampSizes[]? }]` plus the policy `{ maxPerPage, kinds: {kind: max} }`. The Ads package's pane and editor read it.
4. **`placed` on the public page endpoint:** `GET /api/ads/public/page?post=&section=&lang=&placed=top-banner@ad-slot-3&placed=in-article@ad-slot-5~4`. Format: `{code}@{place}` with an optional `~{after}`. Limits: at most 12 `placed` values; each part checked by the same patterns as ids today (`^[A-Za-z0-9_-]{1,40}$`).
   - `PageConfigBuilder.Build` gets `placed`. For each one whose `code` is a placeable slot type, it adds `SlotConfig{ id: place, type: kind, adUnit (from the type, {section} resolved), sizes, reserve, after?, closable? }` and a new `placed: true`.
   - **Per kind, a design that placed that kind wins:** the rule's slots of the same kind are **not** added. Kinds with no placed slot come from the section rule as today.
   - The policy still applies: ads off, not configured, **section off**, **post off** answer the same 404 `No ads: …`. Slots beyond the per-page limit (default **6** placed, `Placement.MaxPlacedPerPage` in the settings document) are dropped and the response carries `rejected: [{ place, reason }]` so Site can log them. An unknown or non-placeable code is rejected with `reason: "unknown-slot"`.
   - Prebid: `PrebidFor` already takes the slot codes of the page; it is given the **codes of the placed slots too**, so bidder parameters per slot type apply to placed slots.
5. **Cache:** the response is already `public, max-age=60`; the `placed` list is part of the URL, so each design's answer caches on its own. Site keeps its own cache key including the list.
6. **Admin pages:** the Slots page gets the `Placeable` toggle and the two new kinds; the Sections page says which kinds a design can override; the Posts-without-ads page is unchanged.
7. **OpenAPI:** regenerate `src/openapi/ads.json` and the generated client (the repo's `openapi.yml` workflow checks the drift).

### 5. Site: "design wins"

1. **Find the markers** in the finished HTML of the page (`<div … data-ad-slot="…" data-ad-place="…">`, regex with timeout, like `AdsInjection`'s other patterns). A CD page with no marker takes today's path unchanged.
2. **Ask the Ads Server** with `placed=` for the markers found (`IAdsSource.GetPageAsync` gets an optional placed list; the cache key includes it).
3. **Write the placeholders:**
   - Each marker becomes `<div class="mud-ad" data-mud="ad-slot" data-ad-id="{place}" …>` **in place**, for the ones the config lists. A marker the config does not list is removed (rejected, ads off for the post or section, unknown code).
   - **Per kind, the design wins:** if the page has any marker of kind K that the config accepted, `AdsInjection` does not inject K from the rules (`top-banner`, `in-article`, `mobile-anchor`). Other kinds still follow the section rule.
   - **In-article with `after`:** the marker's slot is moved to after the N-th paragraph of the first `<article>`, with `AdsInjection.InArticle`'s own rules (never after the last paragraph, one slot per paragraph). The marker itself is removed. A marker without `after` stays where the design put it.
   - **De-duplication:** two markers with the same `place` keep the first. `InArticleMax` caps the placed in-article slots too.
4. **No ads anywhere:** when the page has no ads (Ads Server absent, failing with no last answer, ads off, post off, section off), **all markers are removed**, and the page is exactly what a page without markers would be. This keeps a published page clean for crawlers and keeps "ads off per post" the stronger rule.
5. **Head, nonce and CSP** are unchanged: the config JSON block, the consent tag and the plugin script are added once, every `<script>` gets the nonce, and the strict CSP applies (`AdsInjection.Csp`, `Apply`). A design adds no script and no inline style of its own, so the CSP needs no change.
6. **AMP** pages are not touched (no markers are written there until G5).

### 6. Per-view placement and what a designer does

- **Own view:** the designer opens the view tab (Mobile, Tablet, Desktop), selects a region, and uses the toolbox «مساحة إعلان» or the pane «أضف مساحة». The Studio's insert operation (`StudioHandle.Insert`) runs through the template registry; one insert is one undo step. Moving, changing the slot type or `after`, and removing are the usual placement edits.
- **Linked view:** the pane and the toolbox are disabled with the reason; «ربط/نسخ مستقل» is the existing fork command. The "applies to" chips in Properties already show which views an edit reaches, so a change made in the base is shown as reaching its Linked views.
- **Typical result:** Mobile has a top banner 320×50, one placed in-article slot after paragraph 3 and the anchor; Desktop (Own) has a 970×250 top banner and a `rail` 300×600 in the aside; Tablet follows Mobile; AMP has none until G5.
- **Template library:** a post template saved from a design keeps its ad blocks (the skeleton cards already stripe ad slots, README §7). Applying a template may add ad blocks even for a user without `ads.place` (O8); editing them afterwards needs the permission.

### 7. Permissions and who holds them

| Permission | Where | What | Granted to |
|---|---|---|---|
| `ads.place` | Ads module (new) | The Ad slots pane (edit), the toolbox entry, creating, changing, moving and removing `ad-slot` blocks, reading the slot types | Designer role and the tenant admin; set in the grants screen like every module permission; the playground and the demo seed grant it to the designer demo user |
| `contentdesigner.read` | exists | The Ad slots pane read-only; the Writer's locked view | everyone who reads designs |
| `contentdesigner.arrange` / `structure` | exist | Still needed to open the post and edit its structure; `ads.place` is **in addition** for ad blocks | as today |
| `ads.settings` | exists | The policy: slot types, sections, floors, consent | admin |
| `ads.posts` | exists | Ads off for a single post | desk editors, as today |

**Server rules (CD, `StudioHandle` and `DesignEditor` paths; the Studio mirrors them but never decides):**

1. Insert, change, move, hide, show, token, span or remove of a block whose template has `RequiredPermission` needs it (`access.HasPermissionAsync("ads.place", scopes, ct)`). A refusal names the right in Arabic: «تحتاج إلى صلاحية وضع الإعلانات».
2. Removing a **region** that contains an ad block needs `ads.place` too, so ads cannot be deleted by deleting their section.
3. Fork, Link and Re-sync copy the base's blocks and need only `contentdesigner.views`; Re-sync lists ad changes among the parts so the user sees them.
4. Restoring a revision and applying a template are not edits of one block and need their usual rights.
5. The per-post «بلا إعلانات» stays `ads.posts`, on the Ads module's own page.

### 8. The Writer's read-only view

- The ad block's renderer writes `data-ad-slot` and `data-block-type="ad-slot"`; `WriterLock.AdSlots` also gets `[data-block-type="ad-slot"]`, so the S4 outline and badge («مقفل بواسطة المصمم») apply with no other change.
- The canvas draws the block as a **striped box** with the slot's reserved height (`reserve` from the data: mobile height in Mobile and Tablet, desktop height in Desktop) and a caption «إعلان · أعلى الصفحة · ٣٢٠×٥٠»; the label word «إعلان» is the tenant's label. It is never a real ad in the Studio (decision of the README: the striped placeholders are the default; a "Preview fills" switch is a later option).
- A Writer cannot select the block for editing, cannot see the Ad slots pane (the Writer workspace's fixed list), and the structure operations are refused by the server.

### 9. Checks (CD `DesignRules`, per view)

All are generic and need no Ads type. New `DesignRules.Codes`:

| Code | Severity | When |
|---|---|---|
| `ad-too-many` | warning | More than `ContentDesigner:Ads:MaxSlotsPerView` (default **6**) ad blocks in one view. The Ads Server's own limit is the truth (it drops extras); this warns early. |
| `ad-near-heading` | warning | In Mobile, an ad block of a kind other than `top-banner` placed right after the headline (the top banner is the one allowed there, as Site places it today). |
| `ad-anchor-many` | error | More than one `mobile-anchor` in a view (one sticky anchor per page; Better Ads Standards). |
| `ad-in-amp` | warning | A Linked or Own AMP view holds ad blocks, or its base does: they are left out until G5 (reports each view; message names the count). |
| `ad-no-reserve` | warning | `reserve` is 0 for a kind that needs room (`top-banner`, `in-article`, `rail`, `between`), so the page would shift when the ad loads. |
| `ad-in-body-after` | warning | `in-article` without `after`, or `after` beyond the body's paragraphs when the body is known. |
| `ad-unknown-slot` | warning (Studio side) | The Ads package marks a block whose slot type no longer exists or is no longer placeable (reads the slot types). CD's server does not know slot types, so this shows in the pane and Problems, not in the publish check. |

The consent label: the label word and the consent tool are **Ads policy, not design**: every ad gets «إعلان» from the plugin (`data-ad-label` from `cfg.label`), and the consent tool loads through Site's head additions. A design cannot remove them. The browser check (A2-7) verifies it.

### 10. Outputs pane: the ads column

`design-published.v1` already lists `outputs`. Each output gains an optional **`adSlots`** (count of ad markers by kind: `{ "top-banner": 1, "in-article": 1 }`) and the Outputs pane shows it as a column «الإعلانات» next to the size and the JSON-LD column (README §5, mockup C). The change is additive; existing subscribers (Site, Readers) ignore it.

### 11. Performance and layout shift (CLS)

- **Reserved height.** Every slot type has `Reserve{Mobile, Desktop}` and the plugin sets `--mud-ad-reserve` (`runtime.js`); `.mud-ad` has `min-block-size: reserve + label`. Today that variable is set when the script runs, so a slot injected by rules shifts the page slightly before the script runs. That is **not new**, and A2-5 improves it for placed and rule slots alike: Site writes the placeholder with `style="--mud-ad-reserve:{mobile}px"` plus two CSS variables for the desktop breakpoint, so the room exists in the first paint.
- **Lazy loading.** Placed slots use the same `Lazy` margins and the same IntersectionObserver as rule slots; nothing loads above the fold earlier than before.
- **Marker cost.** One empty `div` per slot in CD's HTML; no script. Site's work is one more regex pass over the HTML, and one extra cached call to the Ads Server per distinct `placed` list.
- **Sticky rail.** `rail` uses `position: sticky` in MudTail's CSS and never exceeds 600 px reserve; only one sticky element (rail or anchor) is allowed per view by the checks.
- **Traffic.** About 8 M page views a month means a handful of distinct designs per section, so the `placed`-keyed caches stay small.

### 12. Backward compatibility

- A post whose design has **no ad block** behaves exactly as today: no marker, no `placed`, no change in Site's path or in the Ads Server's answer.
- A design with ad blocks viewed by an **older Site**: the markers are empty `div`s with no height and are not shown (and they are not an AMP problem, since AMP gets none).
- A design with ad blocks opened by an **older CD** (a downgrade): the template is not known, so `ResponsiveMerge` skips the block (as today for an unknown template) and the `block-template` check reports it.
- The Ads Server stays compatible: `placed` is optional and ignored by older clients; `Placeable` and the new kinds are optional settings fields (missing means the G1 defaults).
- The design file format (`FormatVersion 2`) carries the ad block as it carries any block. An imported design with an unknown slot code opens normally and shows `ad-unknown-slot`.

### 13. What the Studio shows in Arabic RTL

- The pane is in the dock's `right` area, which mirrors in RTL (the dock's start/end follow the language). Title «مساحات الإعلانات», icon `megaphone`.
- Kind names: top-banner «شريط علوي», in-article «داخل المقال», mobile-anchor «شريط مثبّت (جوال)», rail «عمود جانبي», between «بين الكتل». Sizes and counts use Arabic-Indic digits in the Studio's own screens (template-library decision 2: «٣٢٠×٥٠», «٣ من ٦»).
- The canvas box is striped with the Arabic caption «إعلان · أعلى الصفحة · ٣٢٠×٥٠» and mirrors in RTL (caption at the start). All new CSS uses logical properties only.
- Problems use the Arabic messages of `DesignProblem.Message`; every new text is written in Arabic first (`i18n/ar.json`) in both CD and the Ads package.

## Phases

One PR per repository per phase, CI green before review. Sizes: S ≈ a few files and tests, M ≈ a day-sized change in one area, L ≈ several areas.

### A2-0: contract (docs only, this PR)

This plan and its open questions, agreed with you. Nothing else.

### A2-1: Content Designer: the `ad-slot` block and the open catalog (`Module.ContentDesigner`, Core, Rendering, server)

1. Replace the closed catalog by a **template registry** (`BlockTemplate`, "Design" item 2): `related-links` moves into it with no change in behaviour (its tests stay green); `BlockPart.Templates` is removed; `TemplateView` dispatches through the registry.
2. Add the **`ad-slot` template**: the data check (shape, ranges, 2 KB, `slot` pattern, `kind` in the five kinds), the web component (the marker above), the AMP component = none (left out), `RequiredPermission = "ads.place"`.
3. **Server rights:** `StudioHandle` operations and the region removal check `RequiredPermission` through `access.HasPermissionAsync` (permission name only, no Ads reference). Add the Arabic refusal text.
4. `RenderMapping` and `WriterLock`: `data-ad-slot` on the node, the selector gets `ad-slot`.
5. Design checks of §9 that need no Ads data (`ad-too-many`, `ad-near-heading`, `ad-anchor-many`, `ad-in-amp`, `ad-no-reserve`, `ad-in-body-after`) with the setting `ContentDesigner:Ads:MaxSlotsPerView`.
6. Publish: `design-published.v1` outputs gain `adSlots`.
7. **Tests:** registry (existing block tests unchanged); `ad-slot` data check (good, over-size, bad code, `after` out of range); golden HTML web and AMP (empty); `ResponsiveMerge` keeps the block per view; permission refusal for insert, move and region removal; Writer lock selector; each check; an old design opens; OpenAPI drift regenerated if a DTO changes.

### A2-2: Ads Server (`ModularBlazor.Modules.Ads.Server`)

Items 1–7 of "Ads Server changes": `ads.place`, `Placeable`, the kinds `rail` and `between`, the slot-types endpoint, `placed=` on the public page with "design wins per kind", the per-page limit and `rejected`, Prebid parameters for placed slots, the admin pages' toggles, the OpenAPI and client regeneration.

**Tests:** `PageConfigBuilder` with placed slots (per-kind wins, rules fill the other kinds, limit, unknown code, non-placeable code, section off, post off, `after`); the endpoint's validation of `placed`; the permission on the slot-types endpoint; settings migration (old documents load, `Placeable` default); admin page tests for the toggle. The four database providers need no migration if settings stay one JSON document (to be confirmed when coding; if a column is needed, the four providers get migrations).

### A2-3: Ads designer package (`ModularBlazor.Modules.Ads.Server.Designer`, same repo)

The new client project: the **Ad slots pane**, the **toolbox entry** and the **Properties editor** of §3, `i18n/ar.json` and `en.json`, the module info so the Client Modules upload (`ads.zip`/`client/` in the playground) carries it. Depends on A2-1's contribution point and A2-2's endpoint.

**Tests (bUnit, as in `AdminPagesTests`):** the pane lists a view's ad blocks; read-only without `ads.place`; disabled on a Linked view with the reason; the editor refuses a kind that is not placeable; Arabic first, RTL, digits; `ad-unknown-slot` shows.

### A2-4: Studio integration (`Module.ContentDesigner`, Studio client)

1. The pane/toolbox **contribution points** (`StudioBlockContribution`), the pane listing in `IStudioPanels`, and merging a missing pane into a saved layout without bumping the layout key (as the Templates pane did).
2. The Ads package's pane is added to the **Designer** and **Admin** workspaces' default layouts and offered read-only to the **Editor** workspace; the Writer workspace stays without it (README §4 table).
3. The **Outputs column** «الإعلانات».
4. The canvas's striped box and caption with the reserved height; the "applies to" chips on an ad block; the template library's skeleton cards show ad blocks striped (already in the mockups).
5. **Tests (bUnit):** contribution points; layout merge; Writer lock on the ad box; the Outputs column; chips.

### A2-5: Site, MudTail (`Module.Site`, `Platform`)

Site: §5 (markers, `placed=`, per-kind "design wins", `after`, strip when no ads, de-duplication, the cache key). MudTail: a `.mud-ad--rail` style (sticky) and the reserved-height variables so the room exists in the first paint (§11). Platform PR for MudTail, Site PR for Site.

**Tests:** `AdsInjectionTests`-style golden pages: a design with a top banner (design wins; no rule banner), an in-article marker with `after`, markers when ads are off (removed), a rejected marker, duplicate `place`, nonce on every script, CSP unchanged, a page without markers byte-identical to today's output; MudTail plugin tests (`plugin.test.js`) for the rail class and the variables.

### A2-6: AMP (decision: defer to G5)

**Recommended: not part of this build.** A2-1 already leaves ad blocks out of AMP and A2-1's `ad-in-amp` check says so. When G5 exists (RTC to our Prebid Server), a small phase adds: the AMP renderer (`amp-ad type="doubleclick"` with `data-slot`, width and height from `amp.size`, `rtc-config`; `amp-sticky-ad` for the anchor, one per page), the `amp-ad` extension script, an `AmpChecker` pass, and Site's AMP path (the ad unit is `/{network}/…`, so the Ads Server returns `amp: { slot, size, rtc }` for placed slots). The `amp.size` field in the block data is already reserved for it. The data model needs no change then.

### A2-7: Browser check (the Ads playground + the platform lab)

In Arabic RTL first (light 1366 px, dark, 1920 px), then English LTR. Switch users with **Impersonation ("Act as")**, never by signing out and in. Check:

- A designer with `ads.place` places a top banner on Mobile, a rail on Desktop (Own), and an in-article slot after paragraph 3; Tablet follows Mobile.
- A desk editor with only `contentdesigner.read` sees the pane read-only; a writer sees the striped, locked boxes and cannot change them; the server refuses an insert by a user without `ads.place`.
- Publish; open the post as mobile and desktop (client hints / device emulation): the designed slots appear where placed, the rule's top-banner does **not** also appear, the in-article rule still fills when no in-article was placed.
- **Ads off for the post** (ads-off page of the Ads module): the page has no ads and no markers. **Section off:** the same.
- The **«إعلان» label** and the **consent message** (Google Privacy and messaging) show; **floors** come from the per-country tiers (check the floors request); with the Ads Server stopped the page opens with no ads and no markers (fail open).
- **CLS** measured on a designed page (the layout-shift entries in the Performance panel), RTL mirrors, the anchor closes.
- Screenshots and a report go into the PR, as for the earlier browser checks.

## Test strategy and the lab that exists

| Level | What | Where |
|---|---|---|
| Unit | data check, registry, rules, `PageConfigBuilder`, injection golden HTML | CD `tests/…UnitTests`, Ads `tests/…UnitTests`, Site `tests/…UnitTests`, MudTail `plugin.test.js` |
| bUnit | panes, editor, read-only, lock, columns | CD `tests/Module.ContentDesigner.Tests`, Ads `Admin.Tests`-style project for the Designer |
| Integration | the public page endpoint with `placed`; Site's client of it (`AdsSiteSourceTests`) | Ads `IntegrationTests`, Site `IntegrationTests/Http` |
| Browser | A2-7 | the Ads playground (Aspire: PostgreSQL, identity, API, client; tenants `acme` and `globex`) installed next to the CD module |

The Ads playground uses the platform lab's ports (5070/5080/5090), so the A2-7 session runs **instead of** another lab, not next to it, and does not stop anything on the 5070–5090 or 5170–5190 ports that is not its own. Which creatives show in the check is open (O10). Disk on D: is tight, so use one worktree per repository and never run `docker system prune`.

## Order, repositories and size

| Phase | Repo | Depends on | Size |
|---|---|---|---|
| A2-0 | ContentDesigner (docs) | — | S |
| A2-1 | ContentDesigner (Core, Rendering, server) | A2-0 | M–L |
| A2-2 | Ads Server | A2-0 | M |
| A2-3 | Ads Server (new Designer project) | A2-1 (contribution contract), A2-2 (endpoint) | M |
| A2-4 | ContentDesigner (Studio) | A2-1; A2-3 for a real pane | M |
| A2-5 | Site, Platform (MudTail) | A2-1 (marker), A2-2 (`placed=`) | M |
| A2-6 | ContentDesigner, Ads Server, Site | G5; deferred | M |
| A2-7 | all of the above | A2-3, A2-4, A2-5 | S–M |

**A2-1 and A2-2 can run at the same time** in separate sessions and worktrees: the only thing they share is the marker string and the `placed=` format, both fixed in this plan. A2-3 and A2-5 can then run at the same time. A2-4 starts when A2-1 is merged and the contribution contract is out.

## Open questions (recommended answer first)

| # | Question | Recommended |
|---|---|---|
| O1 | Where does the `ad-slot` template's code live? | **CD owns a generic `ad-slot` template** (data shape, renderers, marker); the Ads package only supplies the authoring UI and the slot types. It is the only way CD's server can render the page and check rights without reaching into the Ads module. The README's "registered through `BlockRendererRegistry.With(...)`" is replaced by A2-1's registry. |
| O2 | Where is the placement stored? | **In the design JSON** (as a block part). Not in the Ads Server: the design already has undo, revisions, Linked / Own, templates and export. |
| O3 | How does "design wins" work? | **Per kind:** if the design placed at least one slot of a kind, the rule does not add that kind; other kinds still follow the rule. Simple to explain; the Ads Server and Site both implement it. |
| O4 | How are in-article slots placed inside the body? A block cannot sit between paragraphs of the body content. | **`after` = paragraph number**, realised by Site with `AdsInjection`'s existing rules. The Studio shows the box at the block's region position with the caption «بعد الفقرة ٤», so it is **not** at the exact spot; an exact preview (CD's `BodyBlock` counting paragraphs) is a follow-up. |
| O5 | AMP now or later? | **Later (G5).** A2-1 leaves ad blocks out of AMP and warns. |
| O6 | Add the kinds `rail` and `between`? | **Yes**, both, in A2-2. Without them a designer can only move the three rule kinds, which defeats per-view placement (a desktop aside is the main use). One sticky element per view. |
| O7 | Name and place of the authoring package. | **`ModularBlazor.Modules.Ads.Server.Designer`**, a project in the Ads Server repo beside `…Admin`. If it grows, split into the repo `ModularBlazor.Modules.Ads.Designer`. Both follow the ads naming rule. |
| O8 | May a user without `ads.place` apply a post template that contains ad blocks? | **Yes.** Templates are made by people with `contentdesigner.templates`; editing the ad blocks afterwards still needs `ads.place`. |
| O9 | Which package carries the Studio's contribution contract (`StudioBlockContribution`) and the block registry? | **The CD packages the Ads package already can reference**: the registry in `ContentDesigner.Rendering`, the contribution attribute in the CD client contracts package. Not verified here whether a published CD contracts package exists for client modules; A2-1 checks and adds one if not. |
| O10 | Which ads show in the browser check? | **Google's GPT sample ad unit** (a public test unit; set the network code and ad unit in the playground settings) plus house/test creatives; Prebid with a test bidder only if the G2 lab is up. Not verified in this plan. |
| O11 | Does the Ads Server check that a placed `code` exists at publish? | **No**; it rejects unknown codes at page time (`rejected`), and the Ads package shows `ad-unknown-slot` in the pane and Problems. CD's server stays free of slot knowledge. |
| O12 | Limits: per view and per page. | **6 per view** (CD warning, setting) and **6 placed per page** (Ads policy `Placement.MaxPlacedPerPage`, settings), one anchor, one sticky element. To tune from the first measurements. |
| O13 | What do readers (Readers) do with the markers? | **They are stripped:** `PublicSideHttp` asks CD with `ads=none` (a new render parameter in A2-1) so the reader app never gets a marker. The V3 plan has Readers ask for `view=mobile`, so this matters; whether the reader app shows its own ads is out of scope. |
| O14 | Does applying `contentdesigner.structure` imply `ads.place`? | **No.** `ads.place` is separate by design (money): it is not implied by `arrange` or `structure`, unlike the new CD permissions in README §4. |
| O15 | Show real creatives in the Studio ("Preview fills")? | **No in v1**; striped boxes only. Later: sample creatives in the reserved boxes. |

## Main risk

**The marker contract spans three repositories and a post's page can show an ad where the Studio does not draw it.** CD writes the marker, the Ads Server decides which markers are real slots, and Site rewrites finished HTML. An in-article slot is placed by paragraph number at serve time, so the Studio's box is an approximation. Mitigations: the marker and `placed=` formats are fixed in this plan; both ends have golden tests from the same examples; A2-7 compares the Studio's caption with the real page. The smaller risk is the closed block catalog: A2-1 touches Core, Rendering and the Studio insert path, so its tests must prove that `related-links` still behaves exactly as before.

## Not decided

- **AMP ads** (G5): the exact `amp-ad` parameters, RTC configuration, the AMP ad unit, and the sticky ad.
- **Video** ad plans and breaks (M3; admin page, not CD).
- **House campaigns** (G3) and per-country placement.
- **Per-placement overrides** (sizes, lazy margins, floors for one slot): v1 uses the slot type only.
- **Viewability and reports** (`ads.reports`, G6) by placement.
- **Exact in-article preview** in the canvas (O4) and **Preview fills** (O15).
- **Ads in the reader app** (Flutter) and in newsletters.
- **A/B tests** of placements.
