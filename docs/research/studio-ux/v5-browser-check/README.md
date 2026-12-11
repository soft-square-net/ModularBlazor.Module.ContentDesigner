# V5: browser and output check of the independent views

Phase V5 of the [independent views plan](../views-plan.md) checks, in a real browser and on the published output, what V1 to V4 built: the model and migration (V1, [#104](https://github.com/soft-square-net/ModularBlazor.Module.ContentDesigner/pull/104)), per-view rendering and publishing (V2, [#106](https://github.com/soft-square-net/ModularBlazor.Module.ContentDesigner/pull/106)), the Studio (V4, [#105](https://github.com/soft-square-net/ModularBlazor.Module.ContentDesigner/pull/105)) and serving (V3: Module.Site [#18](https://github.com/soft-square-net/ModularBlazor.Module.Site/pull/18), Module.Readers [#9](https://github.com/soft-square-net/ModularBlazor.Module.Readers/pull/9)). The run was on 2026-12-11. It is a check only: nothing was built, and no code in the product changed.

## Summary

| # | Check | Result |
|---|---|---|
| 1 | Migration of an old design | **Pass** |
| 2 | Studio tabs and commands (fork, edit, link back, re-sync, undo, chips) | **Pass**, with two Studio defects (F1, F2) |
| 3 | Publishing (JSON-LD on every output, `X-Design-Outputs`, per-view problems) | **Pass**; the AMP validator could not run (F5) |
| 4 | Serving through Site (client hints, user agent, `Vary`) | **Pass** |
| 4b | Readers gets the mobile page | **Pass by contract and tests**, not run live (F6) |
| 5 | Module.Ai #20 composes against a migrated design | **Pass** |
| 6 | Studio regressions from the template library | **No regression seen** in a short pass |

Follow-ups are at the end, with severity. None blocks the views work.

## Setup

- **Stack:** the SeoFlow playground (Samples), as the L4 check used it, on its own ports: client 6470, API 6480, site gateway 6485, identity 6490, fake model 6495. Nothing on 5070 to 5090 or 5170 to 5190 was touched.
  - Workspace: git worktrees of `origin/main` for Platform (0e9856c), Content, DynamicFields, ContentDesigner (425ad0b, with #104, #105 and #106), Seo, Keywords, Taxonomies, Storage, Site (664d375, with #18) and Impersonation, all built Debug. Module.Ai is PR #20 (d154889, branch `feat/views-mode-base`).
  - The playground has its ports hard-coded in several places, so the copy used here patched them locally (F8). Those patches are not in this PR.
  - Data volume `v5-check`, removed at the end.
- **The old design:** to get a design that is old in the real sense, the playground first ran the Content Designer from **before V1** (ba89911). It wrote the post and published its design in the old format (`inheritsFrom`, no `mode`). Then the playground was restarted on the merged Content Designer, on the same database.
- **Browser:** the desktop app's built-in browser, emulating 1440, 1024 and 390 px wide. At 390 px the pane also sends a phone user agent and client hints, which is what the Site check needs.
- **People:** Acme Admin (signed in), then Wafa Writer through Impersonation («العمل باسم عضو آخر», a reason given, then «العودة إلى حسابي»). No sign-out and sign-in.
- **Language:** Arabic RTL first, then a short English LTR pass on post 2 as the writer.
- **Data:** post 1 (the migrated one, then made per-view) and post 2 (new, all views Linked). The kind and the scripts are the e2e suite's own helpers. The scripts used are in [`evidence/scripts`](evidence/scripts).

## Results by item

### 1. Migration: pass

- **Data.** The old design read by the new server has `mobile` Own with no base, and `tablet`, `desktop` and `amp` Linked to Mobile. `inheritsFrom` is still written next to `mode` and `base`, as decided. Files: [`design-before.json`](evidence/design-before.json) (old) and [`design-after.json`](evidence/design-after.json).
- **Published bytes.** The same post was rendered before the upgrade (old Content Designer) and after (V1 to V4), then compared byte for byte. All five are **identical**, and `X-Design-Outputs` is `responsive`:

  | Page | Result |
  |---|---|
  | Content Designer render, English | identical |
  | Content Designer render, Arabic | identical |
  | Content Designer AMP, English | identical |
  | Site page, English | identical |
  | Site page, Arabic | identical |

  Files: [`migration-before`](evidence/migration-before) and [`migration-after`](evidence/migration-after).
- **Studio.** The tabs show Mobile with the fork icon (`is-own`), and Tablet, Desktop and AMP with the link icon and «مرتبط بـالجوال» (`is-linked`). See [01](01-migrated-post-rtl.jpg).
- **Widths.** The migrated post's Studio opened at 1440 ([06](06-studio-1440-rtl.jpg)), 1024 ([07](07-studio-1024-rtl.jpg)) and 390 ([08](08-studio-390-rtl-tabs-clipped.jpg), see F2).

![Migrated post](01-migrated-post-rtl.jpg)

### 2. Studio tabs and commands: pass (two defects)

All steps in Arabic RTL, as acme-admin, on post 1.

| Step | Result |
|---|---|
| Tab modes and icons | Pass: `git-fork` for Own, `link` for Linked; the tooltips say what each mode means |
| Menu of a Linked view | Pass: «نسخ مستقل», «ربط بـالجهاز اللوحي», «ربط بـAMP» (not Mobile, the current base) |
| Menu of an Own view | Pass: «انسخ من…» (three), «ربط بـ…» (three), «مزامنة مع الأساس» |
| Fork Desktop («نسخ مستقل») | Pass: toast «صار لعرض سطح المكتب تصميمه المستقل.»; Desktop becomes Own with `base` Mobile and a `baseVersion` |
| Edit Desktop (hide the byline), save | Pass: only Desktop has the hidden byline; **Mobile unchanged** (checked in the saved draft) |
| Change the base | Pass: after a base change, Desktop's tab gets the dot and the tooltip «تغيّر أساسه منذ ذلك: زامِنه لتأخذ تغييراته»; it is still there after a reload |
| Re-sync dialog | Pass: «مزامنة سطح المكتب مع الأساس» opens in RTL with the three parties (الأساس آنذاك, الأساس الآن, هذا العرض), the base's changes with a checkbox each, and «ما غيّره هذا العرض منذ نُسخ (١)» |
| Apply part of it | Pass: with the Summary change un-ticked, «خذ التغييرات المختارة (٢)» applied the other two. Desktop's Summary stayed visible, the column span change arrived, `baseVersion` moved to the new base, the dot went |
| Undo the re-sync | Pass: one step; span and `baseVersion` back as before |
| Link back («ربط بـالجوال») | Pass: confirmation first, «سيترك عرض سطح المكتب تخطيطه المستقل ويتبع عرض الجوال. التراجع يعيده.»; then Desktop is Linked, toast «صار عرض سطح المكتب يتبع عرض الجوال.» |
| Undo the link | Pass: Desktop is Own again with its copy intact (hidden byline, old `baseVersion`) |
| Undo the fork | Pass (English pass, post 2): one undo returns Desktop to Linked |
| «يطبَّق على» chips | Pass: with Mobile active the chips are Mobile, Tablet and AMP (Desktop is Own, so it is left out); with Desktop active the chip is Desktop only. Linked chips read «مرتبط بعرض الجوال: اعرضه» |

Not exercised: clicking a Linked view's chip to be offered a fork, and the template pane's «كل العروض» rule against an Own view.

Screenshots: the menu ([02](02-tab-command-menu-rtl.jpg)), the fork and its toast ([03](03-forked-desktop-toast.jpg)), the re-sync dialog ([04](04-resync-dialog.jpg)), the link warning ([05](05-link-back-warning.jpg)).

![Re-sync dialog](04-resync-dialog.jpg)
![Link warning](05-link-back-warning.jpg)

**Impersonation.** As Wafa Writer (a banner «أنت تعمل الآن باسم Wafa Writer», then «العودة إلى حسابي») the Studio shows the same tabs and the four command menus ([12](12-studio-as-writer-rtl.jpg)).

**English LTR.** The tabs ("Mobile", "Tablet linked to Mobile"…), the Desktop menu ("Own copy", "Link to Tablet", "Link to AMP"), the fork toast and the undo all work, and the layout mirrors ([13](13-english-ltr-menu.jpg)).

**Defects found** (not fixed here, see the follow-ups): F1, the command menu opens at the start of the tab strip, not under the tab; F2, at 390 px the Desktop and AMP tabs are off-screen and cannot be reached.

### 3. Publishing: pass (AMP validator not run)

- **A problem in one view names it.** Publishing was blocked three times, each naming views:
  - with the description and byline hidden in Mobile and the byline hidden in Desktop, the error named `mobile` (twice) and `desktop`;
  - after un-hiding Mobile's, only: `desktop: The required value 'author' (schema.org author) is hidden in the desktop view.`
- **Per-view design.** Desktop was made structurally different: its own region «aside» holding the date. It published (200).
- **`X-Design-Outputs`:**

  | Design | Header, on the web routes and on `/amp` |
  |---|---|
  | Migrated post (all Linked) | `responsive`, no `Vary` from Site |
  | Per-view post (Desktop Own with its own region) | `mobile,desktop` (Tablet equals Mobile) |
  | `?view=amp` | 400, as designed |

- **Same head on every page.** For `view=mobile`, `tablet`, `desktop` and the AMP page: **one** `<script type="application/ld+json">`, in `<head>`, none in the body; the same JSON-LD (identical hash); the same canonical (the page's one address). Mobile and Tablet pages are identical (6424 bytes); Desktop's differs (6503 bytes, with the aside). Files: [`evidence/per-view`](evidence/per-view).
- **AMP validator: not run.** `cdn.ampproject.org` is not reachable from this machine (a 15 s timeout), and the validator tool loads its WASM from there. See F5. What was checked instead: the AMP page has its one JSON-LD in the head, the same canonical, and is byte-identical to the pre-V1 output for the migrated post (item 1).

### 4. Serving through Site: pass

One URL, `http://acme.localhost:6485/en/smoke-stories/harbor-reopens-…`, on the per-view post. Files: [`evidence/serving`](evidence/serving).

| Request | Page |
|---|---|
| iPhone user agent | Mobile page, 7636 bytes |
| Desktop user agent | Desktop page, 7715 bytes |
| Desktop user agent + `Sec-CH-UA-Mobile: ?1` | Mobile page (the hint wins) |
| Mobile user agent + `Sec-CH-UA-Mobile: ?0` | Desktop page (the hint wins) |
| No user agent / curl | Desktop (the fallback) |

- `Vary: Sec-CH-UA-Mobile, User-Agent` and `Accept-CH: Sec-CH-UA-Mobile` are on every answer. (The plan also named `Sec-CH-UA-Platform` in `Accept-CH`; see F4.)
- The responsive post (post 2) answers both devices with the same 7619-byte page and **no `Vary`**, so a CDN keeps one copy.
- **In the browser:** at 390 px (phone user agent) the Arabic page is one column ([09](09-site-mobile-390-ar.jpg)); at 1440 and 1024 px (desktop user agent) it has the date in its own block under the headline ([10](10-site-desktop-1440-ar.jpg), [11](11-site-desktop-1024-ar.jpg)). RTL, one JSON-LD in the head.
- **Readers.** Not run: the playground has no Readers service. `PublicSideHttp` asks for the page, and when `X-Design-Outputs` is not `responsive` it asks again with `view=mobile`; the integration test `HttpSourcesTests` covers both calls. The live endpoint it calls was checked above (`view=mobile` answers the mobile page).

![Site, mobile](09-site-mobile-390-ar.jpg)
![Site, desktop](10-site-desktop-1440-ar.jpg)

### 5. Module.Ai #20: pass

The playground ran Module.Ai PR #20. `GET /api/ai/compose/values?postId=…&part=prop:description` answered 200 and `POST /api/ai/compose` answered 202 for post 1 (migrated, then per-view) and post 2 (schema 2). Both jobs finished `done` with a `text` patch for `prop:description` (the fake model). No error in the log.

### 6. Template library regressions: none seen

A quick pass at 1440 px: the Templates pane «قوالب المنشورات» opens at the start side in RTL with its filters, search, empty state and «احفظ تصميم المنشور قالبًا»; selecting a block opens Properties as before ([14](14-templates-pane-headline-selected.jpg)). The field scope and apply were not walked again (L4 did). The console had no errors at the end (earlier messages had already rolled out of the buffer, so this is not a full console check).

## Follow-ups

| # | Severity | What | Where |
|---|---|---|---|
| F1 | Medium | The view command menu («أوامر عرض …») opens at the start of the tab strip, under the first tab, whichever tab's chevron was clicked (the menu itself is right: it is that view's). In RTL it is at the right edge, in LTR at the left. See [02](02-tab-command-menu-rtl.jpg) and [13](13-english-ltr-menu.jpg). | Content Designer, `ViewTabs.razor` (popup anchor) |
| F2 | Medium | At 390 px the `.cd-viewtabs` strip is `overflow: visible; flex-wrap: nowrap`, so Desktop (partly) and AMP (wholly) are off-screen with no scrolling: the tabs measured at −23 to 74 and −189 to −46 px. They cannot be selected. A wrapping or scrolling strip fixes it. The rest of the Studio at 390 px is a desktop workspace squeezed into four docks, which is not new. See [08](08-studio-390-rtl-tabs-clipped.jpg). | Content Designer, Studio CSS |
| F3 | Low | The re-sync dialog lists a base change that the view already has itself (the byline hidden in both) as a change to take. It does no harm, but it could be shown as "already the same". The labels in the dialog are the fields' English names («أُخفي Summary», «Date published: …»), as O2 of the L4 report. | Content Designer, `ResyncViewWindow` |
| F4 | Low | Site sends `Accept-CH: Sec-CH-UA-Mobile` only. The plan said `Sec-CH-UA-Mobile, Sec-CH-UA-Platform`. Nothing uses the platform, so this is the plan being stale, not a bug. | views plan or Site |
| F5 | Medium (test gap) | The AMP validator did not run, because `cdn.ampproject.org` is unreachable from this machine. Run `tools/amp-validator` on a per-view post's AMP page where the CDN is reachable (CI, or the nightly e2e), and add a per-view design to the e2e suite so it is checked every night. | Samples e2e |
| F6 | Low (test gap) | Readers was not run end to end. Start Module.Readers with its exporter on the playground and check the exported page for a per-view post is the mobile page. | Readers |
| F7 | Low | While the pane is resized by the app, a set browser size is cleared, so the 1440 and 1024 px runs needed the size set again after each navigation. A tooling note, not a product issue. | n/a |
| F8 | Low | The SeoFlow playground's ports are hard-coded in `AppHost.cs`, the identity server's `appsettings*.json` (redirect URIs, CORS), the Blazor client's `wwwroot/appsettings.json` (authority and gateway) and four module defaults (`ApiBaseUrl` of Content, ContentDesigner, DynamicFields and Seo), and the installed-modules catalog. Running a second playground, as this check had to, means patching all of them. A `Playground:PortBase` setting that sets all of these would let two playgrounds run side by side. | Samples, Platform |
| F9 | Low | Not covered here: dark mode, 1366 and 1920 px, a Linked chip's «fork» offer, and the template pane's «كل العروض» rule against Own views. | next check |

## Clean-up

The worktrees `v5ws/*` and `cd-v5` and the Docker volume `v5-check` were removed. The playground and the browser tab were stopped. Nothing was merged, tagged or released.
