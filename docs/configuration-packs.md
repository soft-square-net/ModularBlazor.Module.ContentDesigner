# Templates in configuration packs

[العربية](configuration-packs.ar.md)

A configuration pack carries a tenant's setup from one tenant to another as one versioned file. The platform builds and
installs packs (**Administration → Packs**, or a tenant seed); each module adds its own part. This module's part holds
**document templates** and **block templates**. Fields and displays travel in DynamicFields' part, which this one
names in its `requires`. It needs platform `1.0.0-preview.21` or newer.

## What the part holds

`contentdesigner.pack-part`, version 1:

| Property | What it is |
| --- | --- |
| `templates` | Each template as a [design file](design-files.md) of type `template` (without displays, block templates or contents), and `isDefault` |
| `blockTemplates` | Name, block field, view, part order, hidden parts, style tokens and fixed content |

A post's own design is not part of a pack; export it as a design file.

## Installing

A document template is matched by **kind and name**, a block template by **field, view and name**.

| In this tenant | Result |
| --- | --- |
| None of that name | **Create**. A template that was its kind's default becomes it only when the kind has none |
| The same | **Skip** |
| Different, same name | **Conflict**: this tenant's is kept. Choose *replace* and the pack's takes its place |

These **block** the install, and then nothing is saved: the template's kind is not a published post field (here or in the
pack), a block template's field does not exist, or you lack `contentdesigner.templates`.

A part this tenant cannot place (a value the kind lacks, a style this version does not know, a page display that is not
here) is left out of the template, and the report says which.

All of this module's part is saved in one transaction. When another module's part fails, the platform asks this module to
undo: it removes what it created and restores what it replaced, but leaves anything changed since.

## Limits

- A template is made on this tenant's newest version of its kind.
- Replacing a template or block template takes effect at once: templates have no draft.
- At most 200 templates and 200 block templates.
