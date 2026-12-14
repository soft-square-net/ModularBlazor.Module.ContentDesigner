# Studio design v1: real-app browser check (2026-12-12)

Run on a SeoFlow playground (Module.Content, DynamicFields, Seo, Ai and others) with this branch of Content Designer,
Arabic first and then English, at 1440, 1280 and 390 px. The writer was reached with "Act as".
`proto-*` is the approved prototype (sample data), `app-*` is the real app.

| Screen | Design | App |
| --- | --- | --- |
| Writer, Arabic, 1440 | [proto](proto-writer-ar-1440.png) | [app](app-writer-ar-1440.png), [1280](app-writer-ar-1280.png), [English](app-writer-en-1440.png) |
| Writer, Arabic, 390 | [proto](proto-writer-ar-390.png) | [app](app-writer-ar-390.png) |
| After "Send to desk" | | [app](app-writer-ar-sent.png) |
| Designer, Arabic, 1440 | [proto](proto-designer-ar-1440.png) | [app](app-designer-ar-1440.png), [390](app-designer-ar-390.png), [English](app-designer-en-1440.png) |

## What worked

- No sideways page scroll at any of the three widths, in either language.
- All six Writer tabs open (Write, Add, Media, AI, SEO, Notes).
- "Send to desk" moved a draft to Submitted through Content's real route; the title bar then says "At the desk".
- The Writer / Designer pick is kept after a reload.

## Fixed by this check

- The Designer opened on Output, Templates and History instead of the canvas, structure and properties.
- The assistant sat in the side strip instead of beside Properties.
- Button words were hidden at 1440 px, because the app's sidebar leaves the studio about 1128 px.
- The Writer's top bar took two or three rows at 1440 and 1280.
- The article title was repeated under the app's header. It now shows only in focus mode, which covers the header.
- Selected buttons and the status bar had dark text on the primary colour (`--mud-palette-primary-text` does not exist).
- English buttons were in capitals.
- The Writer's view buttons were words only. They now carry device icons, with names from 1100 px of studio width
  and icons alone below it.
- Body nodes in the structure tree wrapped one word per line.

## Differences left

- The app's sidebar and header surround the studio; the prototype has the whole window.
- "Add block" is under the page and in the Add tab, not between blocks.
- The format bar appears on a text selection and has bold, italic, link, heading and list only.
- No Preview button and no language button (the app shell switches language).
- No AI suggestion card: Module.Ai has no contract for a single suggestion, so the card opens the assistant.
- Designer: pane tabs sit at the bottom (MudDock), the Problems tab has no red count, and the toolbar groups have no
  captions until the studio is 1280 px wide.
- "Ready to send" lists the real checklist, not the prototype's six sample items. Errors do not block sending.
- At 390 px the Writer's top bar still takes several rows.
- Field names in the structure tree come from the content type, so they stay in its language.
- The assistant pane's quick actions look like unstyled browser buttons. That is Module.Ai's pane; not compared with
  how it looks in a dock.

## Console

- `400 /api/seo/check`: the seeded post has no Arabic translation.
- `403 /api/preferences/contentdesigner/studio.workspace`: preferences are not saved while acting as someone.

## Not checked in the browser

- A writer's read-only ad slots and locked layout: the seeded post has no ad slot.
- "Fix" links in the checklist: the seeded post had no problems to fix.
- The Editor and Admin workspaces, the switch to the classic Studio, the dark theme, a real phone.
- Sending a post that a workflow run owns.
