# S6: browser check of the Studio layout work (S1–S5)

Real app, Arabic RTL first, then a short English LTR pass. Playground: SeoFlow Aspire AppHost, the Content Designer (CD) module loaded from this branch's build. Users: writer (read), editor (read + arrange + source), designer (read + arrange + structure + views + source), admin (`contentdesigner.*` + `access.grants.manage`); `ContentDesigner:Studio:ImplyNewPermissions=false` so the workspaces can be told apart. Users were switched with Impersonation (Act as), never sign-out/in. Method follows `../v5-browser-check/README.md`.

## Result in one line

Four defects stopped the new Studio from being usable at all or crashed it (D1, D2, D3, D5); all four are fixed on this branch, one commit each. The remaining defects are small or are one-line follow-ups (below).

## Fixes in this PR (one commit each)

| # | Sev | Defect | Commit |
|---|---|---|---|
| D1 | High | `ar.json` had `"Link"` twice (S4 format bar + All views). `ClientModuleInspector.ReadTexts` threw `ArgumentException` and aborted **every** local client-module install, so the Studio route was a 404 and the menu empty. All views now uses its own key `Link view`. | `ff30800` |
| D5 | High | Ctrl+K: typing any letter crashed the app («حدث خطأ غير متوقع»): `string.Normalize(FormKC)` throws `PlatformNotSupportedException` in Blazor WASM (invariant globalization). `CommandSearch` now falls back to the text as typed. Unit tests run with ICU, so they never saw it. | `544c7fe` |
| D2 | Med | Toolbar clipped at 1440 px RTL (content 1711 px in 1126 px; Check, Publish, Window off-screen). Stopgap: `flex-wrap: wrap`. | `71f934b` |
| D3 | Med | `Workspace="_workspace"` was a literal: Layout button read «التخطيط: _workspace», no radio checked, the Writer ready summary never showed. Now `@_workspace`. | `7ee7bcf` |

## Pass / fail

| # | Item | Result | Note |
|---|---|---|---|
| 1 | `GET/PUT /studio-settings` | Pass | New tenant is `on`; PUT off / new-users / on works; bogus value → 400. Non-admin PUT not tried. |
| 1 | Classic route `/studio/{postId}` | Pass | Opens unchanged, offers «افتح هذا المنشور في الاستوديو الجديد». Nested designer dock not inspected in detail. |
| 1 | New route `/studio-new/{postId}` | Pass | Opened from the classic button and directly. |
| 1 | Per-user toggle persistence | Not checked | "Switch to classic" item exists in the Layout menu; not clicked. |
| 2 | Impersonation to writer / editor | Pass | Banner, «العودة إلى حسابي», no sign-out. |
| 2 | Writer workspace | Pass | Alt+4 ignored; Ctrl+K lists only offered panes; locked badge + read-only banner. |
| 2 | Editor, lowering to Writer | Pass | Alt+3 ignored (no designer), Alt+1 lowers. |
| 2 | Admin → Designer | Pass | Alt+3 gives the Designer pane set. |
| 2 | Workspace pick under Act-as | Fail (Low) | Lowering to Writer while acting as the editor reverts to Editor after reload (one 403 at the switch). Probably the preference write is refused while impersonating; decide whether that is by design. |
| 2 | F8, hidden panes stay hidden | Partly | Alt+0..4 checked; F8 not exercised. A pane *closed on purpose* comes back after reload (see D7). |
| 3 | One dock level, Canvas/Output/All views as document tabs | Pass | |
| 3 | Toolbar groups 1440 / 1280 / 1024 RTL | Pass after D2 | Two rows, nothing clipped, "..." menu at 1024 (shots 08, 09). Real fix is in F1. |
| 3 | RTL mirroring (toolbar, menus, panes) and English LTR | Pass | English at 1440: toolbar mirrored, labels fine (shot 10). |
| 3 | Ctrl+K Arabic folding | Pass after D5 | «مساحه» → «مساحة العمل», «فَحْص» → Check. Alef/yaa variants and Arabic-Indic vs Western digits only unit-tested. |
| 4 | Writer task rail states | Pass | done / optional / todo shown. |
| 4 | Task rail visible at first load | Fail (Med) | See W1. |
| 4 | "Ready to send" checklist | Partly | Clean post shows «لا توجد مشكلات». Fix links not exercised. |
| 4 | Inline Add block | Partly | Button present under the canvas; insertion not exercised. |
| 4 | Floating format bar in RTL | Not tested | |
| 4 | Locked layout read-only + badge | Pass | |
| 4 | Writer at 390 px | Fail (Med) | See W2 (shot 05). |
| 5 | All views tab | Pass | Frames, badges (standalone / linked / copied from), structure × views matrix, fork works, link asks to confirm and says undo is available, re-sync present (shot 07). |
| 5 | Layout manager (admin only) | Pass | Present only for the admin workspace. «افتح مدير التخطيطات» does nothing in Designer (D8). |
| 5 | Tenant default save / restore | Pass | Save current layout → appears in `GET /studio-layouts`; restore built-in → `[]`. Save buttons are disabled for non-current workspaces, with a hint. |
| 5 | Named layouts, precedence user > tenant > built-in | Not tested | |
| 6 | Layout persists across reload | Pass | |
| 6 | New pane appears without reset | Pass | Removed `history` from the saved designer layout; it came back on reload. |
| 6 | Reset layout (Alt+0) | Pass | Back to the built-in arrangement. |
| 7 | Icons (S2) | Pass | No empty SVGs in the page (124 svgs, none without children). `arrow-left` mirroring and alignment-icon swap not measured. |
| 7 | Problems list, Check | Pass | Check runs; list shown. |
| 7 | Publish | Pass | No error; the post stays Live. |
| 7 | Template library, view tabs (Mobile/Tablet/Desktop) | Pass | Both Studios. AMP tab not exercised. |

## Defects still open (ranked)

| # | Sev | Defect | Suggested fix |
|---|---|---|---|
| W2 | Med | At 390 px the Writer dock is the desktop four-column dock squeezed (canvas about 170 px, panels unreadable, Desktop/AMP view tabs off-screen). Same as V5 F2. | A one-pane-at-a-time mobile layout below about 700 px (task rail as tabs). |
| W1 | Med | Writer, first load: the start-side group opens on Contents and the task rail «المهام» sits behind the overflow `>>1`. | Make the task rail the active tab of its group on first load. |
| F1 | Med | `ToolbarFolding` underestimates the View group (fixed 280 px vs about 590 real), so View never folds; wrap in `71f934b` is only a stopgap. | Measure real widths, or let the view tabs scroll or fold into the "..." menu. |
| D7 | Low | A pane the user closed on purpose comes back after reload (the Formats pane did). Either close is not saved or the "add new panes" merge cannot tell new from closed. | Persist the list of known pane ids with the layout and only add ids that were not known. |
| D8 | Low | «افتح مدير التخطيطات» is offered to an admin in the Designer workspace but does nothing (the pane is only placed in Admin). | Switch to Admin first, or hide the item outside Admin. |
| D6 | Low | Console `ObjectDisposedException` (JSObjectReference) in the ErrorBoundary when ending Act-as with the Studio open and on a workspace switch. UI kept working. | Guard the dock interop against disposed references. |
| D4 | Low | After changing the culture and reloading (`location.reload()`), a second copy of the Studio rendered below the first (two Output tabs). A fresh navigation was fine (shot 10). | Dispose the first dock before the client-module hot reload re-renders. |
| P1 | Low | Workspace pick is not remembered while acting as another user (see table). | Decide if by design. |
| T1 | Low | The i18n duplicate-key failure has no test. | Add a test that every `i18n.*.json` has no duplicate keys. |

## Not covered

Dark mode (the pane was dark in some shots, no systematic pass), 1920 px, 1366 px, English at 1280/1024/390, the AMP view tab, Fix links in the Writer checklist, the floating format bar, F8, named layouts and the precedence check, per-user switch persistence, non-admin PUT `/studio-settings`, classic Studio's nested dock in depth, `arrow-left` mirroring measurement, the public site gateway (its container failed to start; not needed for the Studio).

## Screenshots

01 toolbar clipped (before D2) · 02 Layout menu · 03 toolbar wrapped · 04 Writer task rail · 05 Writer at 390 px · 06 Ctrl+K before the D5 fix · 07 All views (Designer) · 08 toolbar at 1280 · 09 toolbar at 1024 · 10 English LTR (duplicate dock after culture reload).
