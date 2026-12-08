# Design files: export and import (X1)

A post's design or a document template can be saved as one JSON file and brought into the same tenant, another tenant or
another installation. The file holds the four views (Mobile, Tablet, Desktop, AMP), each with its own order, arrangement
and style, and the displays they use.

Arabic: [design-files.ar.md](design-files.ar.md).

## In the UI

- **Designs page**, under *Document templates*: choose a template and **Export**, or **Import a template…**.
- **Studio**, Explorer panel: **Export** on each template; under *Design files*, **Export this design** (unsaved edits are
  saved first), **Import into this post…** and **Import a template…**.

Design files live in **Files** (Module.Storage), like every file the platform writes for you. **Export** opens Storage's
*Save to Files* dialog: choose a folder you may add files to and the name; a name that is taken asks first, and
replacing makes the file there a new version. Import picks the file with Storage's file picker (JSON files only) and
reads it through Storage's API, so Storage's rights apply. Nothing is downloaded to or read from your device; without
Files (Storage not installed, or no `storage.access`) the buttons are off.

Import opens a dialog: choose the file in Files, read what would happen, choose on the collisions, then **Import**. Nothing is saved
before that. Into a post, the file becomes the draft as a new revision (`imported` in History); the published design does
not change, and Undo brings back the draft before it.

## The file

`format` is `contentdesigner.design`, `formatVersion` is `1`. A reader refuses a newer version and ignores properties it
does not know. At most 2 MB.

| Property | What it holds |
|---|---|
| `type` | `design` (from a post) or `template` |
| `name`, `description` | The post's title, or the template's name and description |
| `kind` | `{ key, version }`: the post kind. Import needs the same key; another version is noted |
| `views` | `mobile`, `tablet`, `desktop`, `amp`: `regions` and `placements` (part, region, order, hidden, span, tokens, block template by key, display, node overrides), or `inheritsFrom` |
| `pageDisplay` | The page display, if one is chosen |
| `contents` | `{ id, field, index }` for each content the views place |
| `blockTemplates` | The block templates the placements name, by a key of the file (`{field}/{view}/{name}`) |
| `displays` | DynamicFields' `dynamicfields.displays` bundle: each display by field and key, with its revision and its Default, Mobile, Tablet, Desktop and AMP trees |
| `exportedAt` | When |

The file holds no ids of the tenant it came from, except the content ids used to find the same content again.

A design's file carries the default displays of its block fields, the placed displays and the page display. A template
keeps no content of one post, so its file carries the page display (and no content placements).

Only **published** displays are exported; the export says which it left out.

## How an import maps the file

- **Contents**: the same id with the same field, else the same field and place among the post's contents of that field.
- **Displays**: by field and key. New ones are created (published when the source was published). One that differs is a
  collision: yours is kept unless you choose **Replace**, which saves the file's as a draft for you to publish.
- **Block templates**: by field, view and name. The same one is used; a different one with that name is kept unless you
  choose **Add as a copy**.
- **Templates**: by name and kind. A different template with that name gets a copy ("name (2)") unless you choose
  **Replace**.
- **Unplaced**: a part with no matching content or value, a missing region or display, or a style this version does not
  know is left out and listed.

## All or nothing

The preview answers a `stamp` of what it saw. The apply is refused (409) if anything changed since. DynamicFields saves
its displays in one step, then ContentDesigner saves in one transaction; if that fails, the displays just created are
removed again. A replaced display is only ever a draft, so readers never see a failed import; its draft may remain.

## Permissions

| Action | Needs |
|---|---|
| Export | `contentdesigner.read` (and DynamicFields' read right for the displays); in Files, Create files on the folder (Write on a file it replaces) |
| Import into a post | `contentdesigner.arrange` on that post |
| Import a template | `contentdesigner.templates` |
| Choose the file to import | In Files, Read on the file |
| Bring displays in | `dynamicfields.displays`; without it, displays you have are kept and missing ones are left out |
| Create block templates | `contentdesigner.templates` |

## API

| Route | |
|---|---|
| `GET /api/contentdesigner/document-templates/{id}/export` | `{ file, missingDisplays }` |
| `GET /api/contentdesigner/posts/{postId}/design/export` | The same for a post's draft |
| `POST /api/contentdesigner/design-files/preview` `{ file, target: { postId? }, choices? }` | What would happen, and the `stamp` |
| `POST /api/contentdesigner/design-files/import` `{ file, target, choices?, stamp }` | Apply it |

`choices`: `replaceDisplays` (`[{ field, key }]`), `copyBlockTemplates` (file keys), `replaceTemplate`, `name`.

Needs a DynamicFields with `POST /displays/export` and `/displays/import`.
