# S8: closing the gaps (browser check in the real app)

Checked 2026-12-11 on the SeoFlow playground (Aspire, own ports 6470/6480/6485/6490), the S8 branch of the Content Designer,
Arabic RTL first, then English. Users were switched with Impersonation («العمل باسم»), never by signing out and in.
Wafa Writer (`contentdesigner.arrange`, `content.editor`) and the tenant admin were used. Screenshots are small and sit next to this file.

## What changed in the code (this branch)

| Item | Result |
|---|---|
| Writer format bar | Now applies bold, italic, heading 2/3 and list in place. See "The format bar" below. |
| `studio.workspace` oddity | Cause found and fixed with a test: the acting person's workspace pick was kept under one key per browser tab, so it leaked from one acted-as person to the next. It is now per person. A second cause is by design in Platform: while acting as another member preferences are not saved at all (HTTP 403, "they are that member's own"), so an acted-as user's Writer pick only lives in the tab. |
| Intermittent bUnit "no event handler with ID" | Not reproducible: 4 runs of the client suite on `main` plus this branch, all green (752 tests, 4 to 10 s). It was already fixed on `main` by #116 (the studio's bUnit tests run serially). No change. |
| Inline «Add block» menu | Found while checking: the menu was crushed to about 10 px and clipped (`.cd-pop` and the menu both set a block inset). Fixed (two small commits). |

## The format bar

Two defects hid the bar completely in the real app, and neither shows in bUnit:

1. The bar attached with a host element reference that was not set yet on first render, so `host.querySelector is not a function` on every selection change. It now finds its own `.cd-designer`.
2. Canvas blocks are `draggable` with `user-select: none`, so a mouse drag started a block drag and no word could be selected. While the left button is down inside a content block the Writer now gets text selection back; the block is draggable again when the button goes up.

Applying a mark needs no Platform or Content change: the rich text editor has no command API, so the browser ties the selection to the stored HTML (matching the non-white-space characters of the block's own words, not the read-only HTML view) and returns new HTML; the Studio saves it through the same `EditContentValuesAsync` the editor dialog uses, so the server sanitizer and the per-content right (`full` / `basic` / `none`) still apply. Link, a content with several rich values, or a selection that cannot be matched falls back to opening the content's editor, as before. Marks are only added (bold on bold stays); removing a mark is the editor dialog's job.

Seen live: selected words, bar above them in RTL, Italic -> `<em>` saved and shown on the canvas, bar hidden after saving.

## Per-item result

| | Item | Result |
|---|---|---|
| a | Writer checklist «Fix» links | **Pass.** Post with an empty required paragraph: Check lists «Paragraph» مطلوب with «أصلِحها»; it selects and scrolls to the block. A line with no part (Summary, path `/content/description`) correctly has no Fix. `s8-a-checklist-fix.jpg` |
| b | Inline «Add block», incl. one the writer may not add | **Pass after the CSS fix** for the add. The refused path (a writer without arrange) was not run live: Wafa holds arrange. It is covered by unit tests only. `s8-b-add-block-menu.jpg` |
| c | Format bar position in RTL, applying a mark | **Pass after the two fixes above.** `s8-c-format-bar-rtl.jpg`, `s8-c-format-bar-italic-saved.jpg` |
| d | F8 next problem | **Pass.** Before Check: «لا توجد مشكلات»; after Check: F8 selects the paragraph and the Check pane marks the row. `s8-d-f8-next-problem.jpg` |
| e | Named layouts, precedence user > tenant > built-in | **Pass** as the real admin: «احفظ التخطيط باسم…» keeps «تخطيط المدير» and it is listed after a reload. Tenant default saved from the Layout manager; the admin's own layout (Templates closed) wins after a reload; «إعادة ضبط التخطيط» goes back to the tenant default (Templates back), not the built-in. **Not testable while acting as someone**: see G1. |
| f | «Switch to classic» per user; tenant off / on / new-users | **Pass.** `studio.mode=classic` is stored per user and the designs list then opens `/studio/{id}`. Tenant `off`: the list and `/studio-new/3` both end on the classic Studio. `on`: the user's choice wins. `new-users`: Wafa (no choice, never opened classic) opens `/studio-new/3`. |
| g | Ending Act-as with the Studio open | **Pass.** «العودة إلى حسابي» keeps the page on the same post, now in the admin's workspace; no `ObjectDisposedException`; the only console errors were 404s for a broken image id I seeded. `s8-g-act-as-ended.jpg` |
| h | 1280 alone (ar); English at 1280 / 1024 / 390 | **Pass with notes.** 1280 ar: one toolbar row, Tasks / Canvas / Check readable, bar fits. English LTR at 1280 and 1024 is fine. 390: see D2. `s8-h-writer-1280-ar.jpg`, `-1280-en`, `-1024-en`, `-390-en` |
| i | AMP view tab: open, edit, publish | **Pass.** The AMP tab shows its «linked to Mobile» note; the first edit turns it into «independent, copied from Mobile»; Save, then Publish gave «نُشر التصميم». On a post whose required paragraph is not placed Publish is refused with a clear 409 message (my seeded data, not a defect). `s8-i-amp-published.jpg` |
| j | Dark mode at 1440 once | **Pass.** Panes, canvas, bar and task rail are legible. `s8-j-dark-1440.jpg` |

## Defects and gaps, ranked

| # | Rank | What | Status |
|---|---|---|---|
| D1 | High | Format bar never showed; words could not be selected on the canvas | **Fixed** here |
| D2 | Medium | At 390 px the mobile canvas frame is wider than its pane and starts scrolled, so the heading is cut off at the edge (`s8-h-writer-390-en.jpg`). The toolbar and tabs wrap well. | Open |
| D3 | Medium | The inline «Add block» menu was crushed and clipped | **Fixed** here |
| G1 | Medium (Platform) | Preferences are not saved while acting as another member (403). The Studio still toasts «Saved layout…» / keeps the pick in memory, because the preferences client writes behind a cache. So layouts, workspace pick and the classic/new toggle cannot be set or checked as an acted-as user; check them as the real user, or change the preferences client to report the refusal. | Open, not CD |
| D4 | Low | The task rail marks «Headline and summary» done while the summary is empty and Check says «Summary» is required | Open |
| D5 | Low | Arabic Check line says «Paragraph» مطلوب and the Add block menu shows «Body» / «Paragraph»: the field labels are the English schema labels | Open (labels come from the content type, not the Studio) |
| D6 | Low | Layout manager shows the saver as a user id, not a name | Open |
| D7 | Low | At 1280 / 1024 the «published» and «live» chips are partly hidden behind the linked-view icons next to them | Open |
| D8 | Low | Dark mode: the format bar blends with the canvas; it works, but an outline would help | Open |

## Not done

- The refused-add path of «Add block» live (needs a writer without `contentdesigner.arrange`).
- English at 1440 for every item; English was checked for the layout and the format bar's labels only.
- Dark mode at other widths.

## Follow-up fixes (branch fix/studio-s8-defects, not yet re-checked in a browser)

D2, D4, D6, D7, D8 and the toolbox overlay are changed in code (D4 and D6 with tests); the CSS ones were not seen in a browser. G1 needs Platform (the preferences client reports success while the server refuses with 403).
