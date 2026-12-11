# Browser check: S9 polish (CD #126) and A2-10 ad permissions

Date 2026-12-11. New Studio `/contentdesigner/studio-new/{postId}`, Arabic RTL, CD `main` at 585ee58 (includes #127). Screenshots in `img/`.

## Result

| # | Item | Result |
|---|------|--------|
| 1 | D7 toolbar fits at 1280 / 1024 / 390 | **FAIL as shipped, fixed here.** Nav group was 557px min-content (nowrap title), pushing edit/insert/view/publish groups off-screen and making `main` scroll sideways. Fix: `min-width:0; overflow:clip` (01-05, 08) |
| 1 | Toolbox overlay | **FAIL as shipped, fixed here.** The S3 command-palette dialog rule `.cd-palette` also matched every toolbox/library row (shared class), turning each into a fixed 640px box over the toolbar. Scoped to `.cd-palette[role="dialog"]` (06, 07) |
| 1 | D2 (390 canvas) | PASS once the toolbar was fixed |
| 1 | D4 task rail, empty summary | PASS: «العنوان والملخص» stays «للإنجاز» (12) |
| 1 | D8 dark format bar | PASS: 1px lines-token border, no outline (13) |
| 1 | D6 saver name | NOT VERIFIABLE: no Organization module in the playground, the id fallback shows (by design) |
| 2 | No `ads.place`: toolbox ad entry disabled | PASS, with reason text (09, 15). Needs the Ads `.Designer` part loaded |
| 2 | Refused Delete of an ad block | PASS: toast with the `ads.place` reason, block stays (11) |
| 2 | Insert each kind | PARTIAL. Toolbox only creates top-banner: lands at the top (index 0), sensible. The other four kinds exist only in the Ads pane, which appends everything at the end of the main region (see follow-up 1) |
| 3 | User with neither Ads pane nor `contentdesigner.read` (Nora) | studio-new redirects to the classic Studio with a clear 403 message naming `contentdesigner.read` (14). No hang |
| 3 | Erin Editor in the UI | Studio opens; ad entry disabled; Ads pane visible (15) |

## Fixes in this PR (CSS only, `contentdesigner.css`)

1. `.cd-tb__group--navigate`: `min-width:min-content` replaced by `min-width:0; overflow:clip`.
2. Command palette dialog rule scoped to `[role="dialog"]`.
3. Cosmetic: a disabled toolbox entry's reason now wraps under the label (`.cd-palette__why`). Checked live by injecting the rule (15).

Fixes 1 and 2 were verified on a rebuilt module. Fix 3 only as injected CSS.

## Open defects / follow-ups (not fixed here)

1. **Ads pane add is not kind-aware** (Ads Server `.Designer`): `BlockPlacement` is used only by the toolbox and drop planner. Top banner is appended at the end; rail/between/anchor also at the end. Rail-to-side on the Desktop fork and the drop path were not tested.
2. **Studio hangs on «جارٍ فتح المنشور…» with no message** when the post 404s for the user (a user who can read the Studio but not someone else's post, e.g. Dina on Wafa's post 3). Nora gets a message, this case does not.
3. Selected ad block shows the generic «الكتلة كلها» format bar.
4. A 403 appears in the console on block selection / layout change for non-ads users (likely preferences; not traced).
5. D6 name path needs a run with the Organization module.
6. Impersonation page once showed «تعذّرت قراءة الأعضاء» right after returning; a reload fixed it.

## Setup notes

Playground "SeoFlow" on ports 6470/6480/6485/6490 with a private volume. Extra users: Dina Designer (designer@) and Nora NoRead (noread@), seeded in the temp AppHost. The Ads module's `.Client`, `.Admin` and `.Designer` parts must be loaded, otherwise the ad entry is absent rather than disabled. API-side act-as `end()` also ends the browser's act-as session.
