# S7 re-check (new Studio, `/contentdesigner/studio-new/{postId}`)

Branch `fix/studio-s7`, PR 116. Playground: SeoFlow Aspire AppHost on 5070/5080/5085/5090/5095, dev tenant admin, post 75,
Arabic/RTL first, then English. Widths are the browser pane's emulation (the Studio root is about 312 px narrower than the
viewport at 1440 because of the app shell). Users were switched with Impersonation (Act as).

## Result per item

| Item | Result | How it was checked |
|---|---|---|
| W1 Writer opens on the task rail | **Pass** (needed two follow-ups: the default layout ordered Contents before the rail; the checklist sat behind the overflow, so it is also the first/active tab of its group) | Reset layout, then first load as Writer (AR and EN). |
| F1 toolbar never clips | **Pass** at 1440 and 1024 (AR); one row, Check and Window fold into the "..." menu at 1024. 1280 was not measured on its own. English at 1440 only. | Measured the toolbar's scrollWidth against its clientWidth; screenshots. |
| W2 phone layout | **Pass** at 390: one dock, one pane at a time, opens on the canvas, the `>>N` menu lists all panes, view tabs scroll. Desktop returns to a normal dock after resizing back. | Browser at 390, then back to 1440. |
| D7 closed pane stays closed | **Pass** live (closed Formats in Admin, reload: still closed). "A new pane still appears without a reset" is covered by unit tests only. | Browser and `StudioLayoutTests`. |
| D8 Layout manager outside Admin | **Pass**: from Designer the item switches to Admin and opens the Layout manager. | Browser. |
| D6 disposed JS reference | Guarded (`JSDisconnectedException` and `ObjectDisposedException` caught in dock, canvas, format bar, value editor). No console error while switching workspace. Ending Act-as with the Studio open was **not** tested. | Code and console. |
| D4 second Studio after culture change + reload | **Not reproduced** (1 `.cd-studio`, 1 dock). Mitigation: mounts are serialized with a semaphore and re-check the disposed flag. Probably a dev-time double mount. | Browser, `mb.culture=en`, reload. |
| P1 workspace pick while acting as | **By design**: Platform refuses preference writes while acting as another member (403). The pick is kept in sessionStorage and survives reload; a real session writes the preference as before. | Browser (Act as Erin Editor, pick Writer, reload). |
| T1 duplicate i18n keys | **Pass**: new test `No_i18n_file_has_a_key_twice`. | Test. |
| Non-admin PUT `/studio-settings` and `/studio-layouts/writer` | **Pass**: both 403 as the Writer; the setting stayed `on`. | API as Wafa Writer. |
| View tabs overlapped (reported during this check) | **Fixed**: the new toolbar's view tabs are icons only (smartphone, tablet, monitor, zap) with the name and mode as tooltip and screen-reader text; a small link mark shows a Linked view. No overlap at 1440, 1024 and 390 (each tab 54-55 px wide). | Measured item rectangles; screenshots. |

### New defect found and fixed

**R1: "Reset layout" never worked.** `MudDock.dispose()` writes the current layout back to localStorage, after the reset had
removed it, so the new dock loaded the old layout. The dock is now disposed first.

## Not covered (still open)

- Writer checklist "Fix" links (Check reported no problems on the seed post, so nothing to fix).
- Inline "Add block" insertion (every block was already on the page).
- Floating format bar position in RTL, F8, the AMP view tab (beyond it being offered), named layouts and the precedence
  user > tenant > built-in, per-user "Switch to classic" persistence.
- 1280 width on its own; English at 1280, 1024 and 390.
- D6 on ending Act-as with the Studio open.

## Other notes

- The stored `studio.workspace` preference twice came out as `designer`/`editor` after reloads although Writer was the last
  pick; a later explicit Writer pick persisted. Cause not found.
- Some bUnit tests failed intermittently with "no event handler with ID" on different tests in different runs (747/748,
  748/749, then green; 750/750 on the last run). Not compared against `main`.

## Screenshots

`s7-phone-390.jpg` (phone layout), `s7-phone-icon-tabs.jpg` (phone, icon-only view tabs), `s7-writer-ar.jpg`,
`s7-writer-en.jpg` (Writer workspace).
