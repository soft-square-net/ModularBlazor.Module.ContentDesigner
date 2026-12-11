# L4: browser check of the Templates pane «القوالب»

Phase L4 of the [template library plan](../template-library-plan.md) checks the Studio's Templates pane in a real browser and fixes what it finds. This report covers the check run on 2026-12-11.

## Setup

- **Packages:**
  - Platform `1.0.0-preview.37`;
  - DynamicFields `v1.0.0-preview.15`;
  - Content Designer `main` at d0bf02a, which includes #99 and #100.
- **Playground:** the SeoFlow playground (Samples) on its own ports: client 6370, API 6380, identity 6390.
- **Browser:** the desktop app's built-in browser, emulating 1366×768 and 1920×1080, light and dark.
- **Users:** demo users switched with Impersonation («العمل باسم عضو آخر»):
  - Acme Admin: designer, holds `contentdesigner.templates`;
  - Wafa Writer: arranger, holds `dynamicfields.displays.draft`;
  - Rana Reader: added for this check, holds `contentdesigner.read` and `content.author` only.
- **Data:**
  - a published post of kind `e2e.smoke-story`;
  - two post templates;
  - `block.paragraph` and `block.body` displays with tags, AMP trees and a draft;
  - a post with no culture.

  To let field templates apply, the body was given a place of its own in the mobile view.

## Result

| Check | Arabic RTL light, 1366 | Dark | 1920 | English LTR |
|---|---|---|---|---|
| Pane at the start side (right in RTL) | pass | pass | pass | pass (left) |
| Scope: field, then post from the breadcrumb | pass | pass | pass | pass |
| Arabic search folds letters («صوره» finds «صورة») | pass | pass | n/a | n/a |
| Filter and tag chips; filters survive a reload | pass after fix F4 | pass | pass | pass |
| Dashed preview on hover and focus, never in undo | pass after fix F7 | pass | not repeated | not repeated |
| Apply to this view, and to all views: one undo step each | pass | not repeated | not repeated | not repeated |
| Post template: dry-run window, then apply (one undo step) | pass after fix F8 | not repeated | not repeated | not repeated |
| DynamicFields save-display-draft, as arranger Wafa | pass (see O1) | not repeated | not repeated | not repeated |
| Save post template, as designer | pass after fix F9 | not repeated | not repeated | not repeated |
| Properties «القالب» row (pane open, and the picker when closed) | pass after fix D1 | not repeated | not repeated | not repeated |
| AMP view card | pass («جاهز لـ AMP», AMP badge) | pass | not repeated | not repeated |
| Reader with `contentdesigner.read` only: no apply, no save | pass after fix F10 | not repeated | not repeated | not repeated |
| Arabic-Indic digits | pass after fixes F5, F8, D1 | pass | pass | n/a |
| Post with no culture opens in Arabic RTL | pass | not repeated | not repeated | n/a |
| Dock in RTL: splitters, auto-hide strips, flyouts | pass | pass | pass | pass |

"not repeated" means the theme or size does not touch the behaviour. Dark mode and 1920 px were checked for layout and contrast.

## Found and fixed

Content Designer fixes are in [ModularBlazor.Module.ContentDesigner#101](https://github.com/soft-square-net/ModularBlazor.Module.ContentDesigner/pull/101). The DynamicFields fix is in [Module.DynamicFields#76](https://github.com/soft-square-net/ModularBlazor.Module.DynamicFields/pull/76).

| # | What was wrong | Fix |
|---|---|---|
| F1 | The pane did not fill its dock pane, so the whole pane scrolled instead of the card list. | `.cd-tpl` added to the rule that makes module panes fill their dock pane. |
| F2 | Post template cards showed the headline at full size. | The `--page` stage draws the page at one third. |
| F3 | Field template previews stayed on «جارٍ التحميل…» for a content nested in another, such as a paragraph in the body. | `StudioDisplays.LoadAsync` loads the keys asked for nested contents. |
| F4 | A field tag chip also filtered the post templates, so the post showed «٠ قالبًا» with no chip on. | Each scope keeps its own tags (`PostTags`). |
| F5 | The count read «١ قالبًا» and «٣ قالبًا». | Arabic plural forms: لا قوالب، قالب واحد، قالبان، ٣ قوالب، ١٢ قالبًا، ١٠٠ قالب. |
| F6 | Applying to a nested content, or to a content shown through the body, did nothing and said nothing. | A notice explains it and offers «حدّد Body»; apply, the dashed preview and save are hidden there. |
| F7 | The dashed preview stayed after the mouse left and after apply. | The canvas always passes `Ghost`. A Blazor parameter left out keeps its last value. |
| F8 | The dry-run window read «2 تغييرات» and «4 من العروض». | Arabic plurals for changes, in Arabic-Indic digits. |
| F9 | After «احفظ تصميم المنشور قالبًا» the list kept its old cards until a reload. | The list and its tags load again after a save. |
| F10 | The reader saw «احفظ تصميم المنشور قالبًا» (disabled) and «طبّق…». | A reader sees no apply or save. The post save also needs `contentdesigner.templates`. |
| F11 | In dark mode the search mark had near-white text on pale yellow. | The mark keeps dark text (#2b2200). |
| D1 | DynamicFields' template picker counted «3 قالبًا». | `DisplayLibrary.TemplateCount`: Arabic plurals in Arabic-Indic digits. |

### Before and after

The pane height (F1) and the post cards (F2), before and after:

![Before](01-before-pane-height-and-post-cards.jpg)
![After](02-after-pane-height-and-post-cards.jpg)

Arabic search folding, and the notice for a content inside the body (F6):

![Search](03-arabic-search-fold.jpg)
![Nested notice](04-nested-content-notice.jpg)

The dashed preview on the body, and the dry-run window before F8:

![Preview](05-dashed-preview.jpg)
![Dry run](06-dry-run-window-before.jpg)

The two save dialogs: Content Designer's save post template (as admin), and DynamicFields' save-display-draft (acting as Wafa Writer):

![Save post template](07-save-post-template-dialog.jpg)
![Save display draft](08-save-display-draft-dialog-acting-as-writer.jpg)

The DynamicFields picker count, before and after (D1):

![Picker before](09-picker-count-before.jpg)
![Picker after](10-picker-count-after.jpg)

The reader (F10), and a post with no culture opening in Arabic RTL:

![Reader](11-reader-read-only.jpg)
![No culture](12-post-with-no-culture.jpg)

Dark mode: the AMP view, the search mark before and after (F11), and the whole Studio:

![Dark AMP](13-dark-amp-view.jpg)
![Mark before](14-dark-search-mark-before.png) ![Mark after](15-dark-search-mark-after.png)
![Dark](16-dark-1366.jpg)

At 1920 px, an auto-hide flyout in RTL, and English LTR:

![1920](17-1920.jpg)
![Flyout](18-rtl-autohide-flyout.jpg)
![English](19-english-ltr.jpg)

## Not fixed here (follow-ups)

- **O1, Platform shell.** While acting as another user, the «أنت تعمل الآن باسم» banner (`.blz-acting`, `z-index` 1300 in `ModularBlazor.BlzWebClient`) covers the bottom of dialogs at 768 px height. The save button of DynamicFields' save-display-draft dialog sat under it. Dialogs should keep clear of the banner, for example with a bottom inset while it shows.
- **O2, labels in English.** In the Arabic UI the breadcrumb and title use English field labels ("Paragraph: …", "Body"). These come from the field's label and `RenderMapping.Label`.
- **O3, canvas culture.** The canvas shows the post's English values while the Studio culture is `ar`.
- **O4, uppercase.** MudTail's button `text-transform` uppercases Latin words in Arabic labels («حدّد BODY»).
- **O5, previews.** `block.body` template previews draw a shimmer rather than a page. The DynamicFields picker also leaves `block.body` cards as skeletons.
- **O6, the "Fits this view" chip.** It leaves out displays that have only a default tree. The L3 hand-over records this as by design.
- **O7, flyouts.** Auto-hide flyouts stayed open after Escape and after a click elsewhere. This happens in LTR too, so it is not an RTL issue. It needs a look with real pointer input.
- **O8, cancelled loads.** `displays/resolve` requests show as cancelled (`ERR_ABORTED`) when the scope changes. This is expected, but noisy in the network log.
- **O9, saved-look title.** «احفظ الشكل الحالي قالبًا…» prefills the title from the display key («default (نسخة)»), not from its title.

## Not checked

- **Dock drop zones.** Dragging a tab to show the drop zones needs native HTML5 drag events, which the browser tools cannot drive. Splitters, auto-hide strips and flyouts were checked.
- **Behaviour in dark mode, at 1920 px and in English.** These passes checked layout, contrast and the start side. They did not repeat every apply and save.
- **Arabic search in English.** It is the same code path.

## Demo grants

Arrangers can now save template drafts in the demos:
- **SeoFlow:** [ModularBlazor.Samples#22](https://github.com/soft-square-net/ModularBlazor.Samples/pull/22) grants `dynamicfields.displays.draft` to the SeoFlow writer and editor.
- **NewsRoom:** no change. Only its admins hold `contentdesigner.*`, and they already hold `dynamicfields.*`.
