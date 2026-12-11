# A2-7: browser check of the ad slots feature

Phase A2-7 of the [ad slots plan](../ads-slots-plan.md) checks the whole feature in a real browser: the Ads Designer package in the Studio, then the real Site page. This report covers the check run on 2026-12-11, in Arabic RTL, light, at 1920 px. The check was cut short (see "Not tested"), so it is a partial pass, not a sign-off.

## Setup

- **Packages:** Platform `1.0.0-preview.38`; Content Designer, Site, Content, DynamicFields, Seo and the other modules at `main` (after #119, #120, Site #19); Ads Server at `main` (after #7, #8) plus the fix PR below.
- **First, the known gap:** the Ads Designer package still carried provisional copies of `IStudioDesignView`, `StudioBlock` and the block attribute. It now uses the Platform ones, and changes an ad block with the `setdata` op (Ads Server #9).
- **Playground:** SeoFlow (Samples) on its own ports: client 6470, API 6480, identity 6490, Site gateway 6485. Playground changes (ports, an `Ads` block, a designer demo user `Dina Designer` with `ads.place`, `ads.posts` and `contentdesigner.views`) were made in a local Samples worktree and are not in a PR.
- **Ads settings:** Google's test network code and ad unit `Travel/Europe/France/Paris`, so no real creatives. Every slot used that test unit.
- **Browser:** the desktop app's built-in browser; users switched with Impersonation: Acme Admin, Dina Designer, Wafa Writer. Erin Editor was not opened.
- **Data:** tenant `acme`, kind `e2e.smoke-story`, two published posts with eight-paragraph bodies.

## Result

| Check | Result |
|---|---|
| «مساحات الإعلانات» pane in the Admin workspace | pass; it sits in the overflow menu of a narrow dock group with Properties and SEO (see O1) |
| Pane in the Designer workspace (Dina) | pass, its own tab |
| Toolbox entry «مساحة إعلان» under «كتل من الوحدات» | present; hint «حدّد منطقة أولاً»; clicking and dragging not tested |
| Place a top banner in Mobile | pass; striped canvas box, caption «إعلان · أعلى الصفحة · ١٠٠ بكسل» in Arabic-Indic digits |
| Properties editor: kind and "after" | pass; part id `block:ad-slot-1` kept; caption follows («بعد الفقرة ٣») |
| Undo and redo | pass; a kind change is one step |
| Linked view (Desktop) | pass; pane disabled with «هذا العرض مرتبط بـ الجوال — انسخه أولًا…» |
| Fork button | **fail for Admin**, pass for Designer; fixed (F1) |
| Own Desktop view: add rail and top banner, save | pane and draft API keep them; **canvas does not draw them** (D1, open) |
| Problems: `ad-in-amp`, `ad-too-many` (7 of 6) | pass |
| Problems: `ad-unknown-slot` (type `nope`) | pass in the pane's own list; **not in the Studio's Problems list** (D3, open) |
| Outputs: ads column | pass; «الإعلانات ٧ · أعلى الصفحة ١، داخل المقال ٦» |
| Writer (no `ads.place`): read-only pane with a reason; Delete on the canvas does nothing | pass; the pane wrongly tagged every row as an unknown type (F2, fixed) |
| Site: markers become reserved placeholders per view | pass; mobile and desktop UA differ for an Own Desktop view (post 2: rail + top banner on desktop, top banner on mobile) |
| Site: design wins over rules per kind | pass; the rule's in-article and mobile anchor stay where the design has none |
| Site: in-article "after paragraph N" | **fail**: counted the summary, byline and date lines; fixed (F3) |
| Site: ads off for one post | pass; markers gone after about 30 s (the page config cache) |
| Site: AMP page | pass; no ad markers |
| Site: policy | a designed page carries no policy, by design; the site's own page gets the nonce one |
| Classic Studio unchanged | not tested |

## Found and fixed

| # | Defect | Fix | CI |
|---|---|---|---|
| F1 | The fork button never showed for Admin: `HoldsPermission` only knew `ads.place` and not `contentdesigner.views` | [Content Designer #121](https://github.com/soft-square-net/ModularBlazor.Module.ContentDesigner/pull/121) | pass |
| F2 | A user without `ads.place` cannot read the slot types, and the pane then tagged every row «نوع مساحة غير معروف» | [Ads Server #9](https://github.com/soft-square-net/ModularBlazor.Modules.Ads.Server/pull/9) (second commit) | see PR |
| F3 | "After paragraph N" counted a designed page's own `<p>` lines, so the ad landed before the body | [Site #20](https://github.com/soft-square-net/ModularBlazor.Module.Site/pull/20) | pass |

## Open defects, ranked

1. **D1: ad blocks in an Own view are not drawn on the canvas.** `ResponsiveMerge` takes the structure view's blocks, so a block added to a forked Desktop view shows in the pane and publishes (checked on the Site) but is invisible in the Studio. Bigger than a small fix: the canvas must draw each view's own blocks.
2. **D2: the Admin workspace hides the pane and Properties together** in one narrow dock group's overflow menu, so you cannot see both at once.
3. **D3: the Studio's Problems list does not show `ad-unknown-slot`.** Only `ad-in-amp` and `ad-too-many` appeared there; the pane's own list shows the unknown type. The A2-4 problem source may not be merging that code.
4. **Minor:** Latin digits in the `ad-in-amp` and `ad-too-many` messages and in the Properties span options («1 من 12»).

## Not tested

- Editor (read-only pane); user with no `ads.place` and no pane access at all; toolbox disabled with a reason; drag and drop refusal; Structure remove refusal; server refusal on save.
- Over-limit per kind; the floors request; section rules off; Ads Server stopped.
- CLS (reserved height) measured; the consent (CMP) label rendered; browser console on the Site page.
- Dark mode; widths 390, 1024, 1440; the whole English LTR pass.
- Classic Studio unchanged; the import-design server guard.
