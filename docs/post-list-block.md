# Post lists on a page (`block.posts`)

Arabic: [post-list-block.ar.md](post-list-block.ar.md).

A `block.posts` block shows other posts on a designed page, such as a front: one post, or the newest posts of a section,
a tag or the whole site. DynamicFields has the field (its `docs/post-list-block.md` says what its values are and how to
add it to a post's body); Content renders each post through its post kind's list display (its `docs/list-displays.md`).

## What the page shows

| Page | Display view | When a post has no HTML |
| --- | --- | --- |
| Canonical (responsive: Mobile, Tablet and Desktop) | The display's **Default** tree | Its title as a link, and its summary |
| AMP | The display's **AMP** tree; the Mobile tree when the tenant's AMP is off | The same |

The canonical page is one HTML document for every screen, so it takes the Default tree and arranges the items with CSS
(`card` is a grid). On the AMP page an item's HTML is used only when Content says it is AMP markup and it passes this
module's AMP check; otherwise the post is listed by its title and summary, so one item never makes the page invalid. A
`<amp-video>` or `<amp-audio>` inside an item gets its extension script like any other.

The posts are the **published** versions, with the files they were published with, and a withdrawn file shows as
"Image withdrawn". A post that is taken down leaves the list. The page never lists itself. A list with nothing to show
draws nothing, not even its heading.

## Markup and accessibility

```html
<section aria-labelledby="cd-posts-…">      <!-- aria-label="Posts" (ar: "منشورات") without a heading -->
  <h2 id="cd-posts-…">More news</h2>
  <ul data-cd-posts="card"><li>…</li></ul>
</section>
```

With a heading the posts' titles are `h3`, without one `h2`. The language and direction are the page's.

## Caching

A published page with post lists reads them before looking in the render cache, and what they show (display, view and
each item) is part of the key: a new, changed or taken down post shows as soon as Content serves it. This is one request
to Content per block on each page view, at most 10 blocks of 20 posts.

## Limits

- The studio's canvas shows what the block lists ("Post list: of a section, shown as card"), not the posts. **Preview**
  shows them.
- A design that names a page format is rendered by Content, which leaves the block out.
- A Content without `?device=` and `?post=` on its public lists gives the Default tree on AMP too (the AMP page then
  lists the titles), and a single post shows only while it is among the latest ones.
- RSS and Atom feeds are not made from designed pages: Module.Seo's feeds carry titles, summaries and lead images only.
