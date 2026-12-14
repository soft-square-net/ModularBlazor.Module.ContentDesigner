# Studio design v1

`studio-v2-design-v1.html` is the clickable prototype the New Studio's look follows: a Designer screen (the Workbench) and a
Writer screen (the focus canvas), with a visible switch between them. It runs on sample data; the Studio keeps its own rules
(schema, rights, the Writer's read-only layout and ads, save and publish). Open the file in a browser.

The classic Studio is not restyled.

## The Writer screen (stage 2)

No dock: `Panels/WriterShell.razor` is a rail (Write, Add, Media, AI, SEO, Notes), the canvas, and one side column.
What brings a pane forward elsewhere picks a rail tab here (`Studio/WriterTabs.cs`). `Panels/WriterActions.razor`
runs the toolbar's own command list in the title bar. AI and SEO are the other modules' panels, mounted with
`mb-module-panel`.

Kept different from the prototype:

- The page is the real canvas, so "Add block" sits under it and in the Add tab, not between every two blocks.
- The format bar shows above selected words with the commands the rich text value supports (bold, italic, link,
  heading, list); the prototype's underline, image, quote and rewrite are not offered.
- A Writer has no dock layout: Reset layout and named layouts are not offered there, and a tenant's default layout
  applies only through the panes it switches off.

## Send to desk and the AI card (stage 3)

- **Send to desk** is Content's own submit (`POST api/content/posts/{id}/submit`, `Studio/DeskSubmit.cs`). The button
  shows only when Content answers `actions.submit`. It saves unsaved changes first. A post that a live workflow run owns is
  refused by Content while the workflow commands are on, and the writer reads that reason: advancing such a post from the
  Studio needs a decision (which pending workflow answer "Send to desk" stands for) and a contract Elsa does not offer
  to this module yet.
- Errors in "Ready to send" do not block sending: Content has no such rule, and this stage adds none.
- **The AI suggestion card is not built.** Module.Ai offers only its own panel. A card that suggests on its own needs a
  contract to ask for one suggestion, and a decision to send a writer's text to a model without being asked (and to pay
  for it). The card in its place opens the assistant.

