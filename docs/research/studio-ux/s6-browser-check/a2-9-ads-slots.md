# A2-9 — Ad slots, the rest of the browser check

Date: 2026-12-11. Follows [A2-7](a2-7-ads-slots.md). Built-in browser, a SeoFlow playground on our own ports
(6470 client, 6480 API, 6485 Site, 6490 identity), latest `main` of Content Designer (#123), Ads Server (#10),
Site (1a23f13) and Platform (#177). Arabic RTL first, English LTR second.

## Setup

- A shallow workspace of Platform and the modules, all built Debug; the Samples playground `samples/SeoFlow` from `origin/main`.
- The playground had to be moved off the usual ports (the user's own run owns 5070-5090 and 5170-5190). Platform hard-codes
  5070/5080/5090 in the web client, identity and OpenAPI settings, so those were patched in the temp clone only. The modules also
  default to `ApiBaseUrl` 5080, so each got `Modules__Settings__<module>__*__ApiBaseUrl` pointing at 6480 in the AppHost
  (without it: 503 "post kinds could not be read from DynamicFields").
- AppHost additions (temp, not committed): user `designer@modular.local` (Dina Designer: `contentdesigner.*`, `ads.place`, `ads.posts`),
  and an `if Playground:Ads` block loading the four Ads Server parts with `Site__Ads__Enabled=true`.
- Ads settings: enabled, a Google test network and ad unit, a test AdSense publisher id, every slot kind on one test ad unit.
- Data: tenant acme, kind `e2e.smoke-story`, two published posts. Users: Acme Admin, Dina Designer, Wafa Writer, Erin Editor;
  switched with Impersonation (Act as).
- **Lesson:** the Studio saves each user's layout **on the server** (`studio.layout/{workspace}`), with the browser as a fallback.
  Clearing `localStorage` is not enough for a clean layout. Use *Layout → Reset layout*. This is what made D2 look broken
  (see below).

## Results

| Check | Result |
|---|---|
| D1 own-view ad blocks drawn on the canvas | **Pass.** Post 1 Desktop was forked; adding a top banner and a rail drew «إعلان · أعلى الصفحة · ٢٥٠ بكسل» and «… · الشريط الجانبي · ٦٠٠ بكسل»; save kept them. |
| D2 Ads pane in its own dock group (Admin) | **Pass on a default layout** (`Ad slots, Layout manager` is its own group under Properties). On an *existing saved layout* it joins the old right group (see open defect 4). |
| D3 `ad-unknown-slot` in the Problems list | **Pass.** |
| D4 Arabic-Indic digits | **Pass** in the pane, canvas captions, option labels («٣٢٠×٥٠»), counts («٨ من ٦ مساحات») and every problem message. |
| Editor/Writer read-only pane | **Pass after fix.** Warning «لا يسمح حسابك بقراءة أنواع المساحات الإعلانية (ads.place)», add select and buttons disabled. The row tag «نوع مساحة غير معروف» wrongly showed on every row (F4, fixed). Erin Editor has the same grants as Wafa (no `ads.*`); not opened separately. |
| User with no `ads.place` and no pane access | **Not testable.** The pane needs `ads.place` *or* `contentdesigner.read`, and the Studio itself needs the latter, so no user can open the Studio without the pane. |
| Toolbox disabled with a reason | **Deviation.** For a user without `ads.place` the whole «كتل من الوحدات» section is absent (the host filters it by permission). Admin sees it disabled with «حدّد منطقة أولاً» when no region is selected. |
| Drag/drop refusal, Structure remove refusal | **Refused, silently.** Select the ad in Structure and press Delete: nothing changes and nothing is said (same as the canvas in A2-7). |
| Server refusal on save | **Pass.** As Writer, add / remove / move of an ad on a view PUT → 403 «You need the right to place ads (ads.place) …». An unrelated edit in the same view → 200. |
| Over-limit per kind | **Pass.** Post 2 mobile with 8 ads: Problems shows `ad-in-amp`, `ad-too-many` (8 of 6), `ad-over-limit` ×2, `ad-kind-over-limit` ×2 (top banner, rail). The Site kept 6 slots and removed the extra markers. The CD publish check refuses two sticky anchors (409). |
| Section rules off | **Pass.** `/api/ads/public/page` → 404 "ads are off in this section"; the Site had no `.mud-ad`, no GPT/CMP script, no config script and no ad errors. |
| Ads Server stopped | **Not isolated.** Restarting the playground without `--Playground:Ads` did not unload the module: the WebApi still answered `/api/ads/public/page` (200), the Studio still showed the Ad slots pane, and the Site still served ads. The module seems to stay registered in the data volume. Side result: the Site, started fresh, served the already published pages with ads and no new errors. A real "Ads Server unreachable" test needs a separate run with the module never installed, or a network block. |
| CLS / reserved height | Ad boxes: top banner reserved 250 + label 20 = 270, rendered 270, **no ad-caused shift**. The page's CLS is 0.316 from the lead image (open defect 5). |
| Consent label | «إعلان» (ar) / "Advertisement" (en) via `::before` of `.mud-ad`. Google's consent script loaded for the publisher id; no dialog (test id). |
| Console on the Site | One ad warning: N1 below (fixed). Google's `enableLazyLoad` deprecation. A 404 on `?format=full-long-read` on every page, with or without ads. |
| Dark mode | Canvas block and pane readable; the pane's selects were white on dark (D5, fixed). |
| Widths 390 / 1024 / 1440 | 1440 fine. 1024: pane 183 px wide, select and remove button clipped by 20 px (D6, fixed). 390: pane stacks, no horizontal scroll. Site at 390: top banner 120 (100 + label), mobile anchor fixed at the bottom, no horizontal scroll. |
| English LTR pass | Studio: tabs not duplicated, captions «Ad · Top of the page · 100 px», pane «8 of 6 slots in this view». Site: `dir=ltr`, label "Advertisement". |
| Classic Studio unchanged | Opens at `/contentdesigner/studio/{id}` with no console errors; it lists the Ad slots tab like the other contributed panes. |
| Import-design server guard | **Pass.** As Writer the preview answers 200 and the import 403 with the same ads.place message. |

## Found and fixed (PRs open, not merged)

- **N1 — placed `rail` and `between` slots were never served** (Platform [#178](https://github.com/soft-square-net/ModularBlazor.Platform/pull/178)).
  MudTail's `SLOT_TYPES` lacked them: the console said `unknown type "rail"` and the reserved 620 px box stayed empty.
  Added both, with a test.
- **F4, D5, D6** (Ads Server PR #11): the unknown-type tag no longer shows when the types could not be read; the pane's inputs
  take the theme colors; the list and rows no longer overflow a narrow pane.

## Open defects, ranked

1. **Toolbox hides the ad entry for users without `ads.place`** instead of showing it disabled with a reason (the plan said disabled). Low; the pane explains. Fix in the host's contribution filter.
2. **Silent refusal** on Structure/canvas Delete of an ad without `ads.place`. Low-medium: say why (a toast).
3. **A new top banner is appended at the end of the region**, so its caption says "top of the page" but it sits after the body, on the canvas and on the Site. UX; the Site places the kind by position in the design.
4. **Existing saved layouts** get the Ads pane merged into their old right group (the merge adds new panes to the area), so D2's own-group placement only shows for new users or after *Reset layout*. By design of the merge; mention in release notes.
5. **Lead image without `width`/`height`** → CLS 0.316 on the Site (Content/Site render, not ads).
6. **Toolbox list paints over the toolbar** in the Writer and Designer workspaces (a height-0 bottom group with visible overflow), as a blurred dark overlay. Not ads.
7. `GET ?format=full-long-read` 404 on every Site page (`site-formats.js`). Not ads.
8. No screenshots are kept in this report (they stayed in the tool results).

## Not tested

- A user without the pane and without `contentdesigner.read` (cannot reach the Studio).
- Erin Editor opened in the UI (same grants as Wafa).
- A real consent dialog (needs a real publisher id).
- Drag and drop of an ad block by pointer (only the Delete path and the server refusal).
