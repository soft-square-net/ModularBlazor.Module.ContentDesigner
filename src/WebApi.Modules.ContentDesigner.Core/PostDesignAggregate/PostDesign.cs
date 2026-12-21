using soft.square.net.WebApi.Modules.ContentDesigner.Core;
using System.Text.Json;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;

/// <summary>
/// The published state of a design: its views, frozen, and what it was checked against. <see cref="Pins"/> holds the
/// revision of each content the checks saw; <see cref="NodeIds"/> maps the design's content ids to the post's node ids,
/// so the public renderer finds them in the published document (which carries node ids only).
/// </summary>
public sealed record PublishedDesign(
    int DesignVersion,
    DesignViews Views,
    int KindVersion,
    IReadOnlyDictionary<string, int> Pins,
    IReadOnlyDictionary<string, string> NodeIds,
    string PublishedBy,
    DateTimeOffset PublishedAt);

/// <summary>
/// The four-view arrangement of one post (a Content post, by its id): one per post. It is made from a document
/// template (or the starter), edited as a draft, and published once the checks pass, which freezes the draft and pins
/// the content revisions it was checked against. Contents attached to the post later land in <c>items</c>.
/// <para>Every change of the views (made, saved, a template taken, published, restored) records a
/// <see cref="PostDesignRevision"/> in the same save: <see cref="Recorded"/> holds the ones this change made (the
/// history itself is read through its own repository, never loaded with the design).</para>
/// </summary>
public sealed class PostDesign : AggregateRoot<int>, ITenantOwned
{
    public const int KindMaxLength = 100;
    public const int PublicIdMaxLength = 64;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly List<PostDesignRevision> _recorded = [];

    private PostDesign() { } // EF Core

    public string TenantId { get; set; } = "";

    /// <summary>The Content post's id.</summary>
    public int PostId { get; private set; }

    /// <summary>The post's public id (Content's <c>/public/{publicId}</c>), which the public render routes use.</summary>
    public string PublicId { get; private set; } = "";

    /// <summary>The post's kind: a DynamicFields root field key (<c>post.news</c>) and the version the design was made on.</summary>
    public string Kind { get; private set; } = "";
    public int KindVersion { get; private set; }

    public int? BasedOnTemplateId { get; private set; }
    public DesignViews Draft { get; private set; } = DesignViews.Starter;
    public PublishedDesign? Published { get; private set; }

    /// <summary>
    /// The field versions the published post is made with, as DynamicFields gave them when the design was published (a
    /// published version never changes): the public page applies their value rules with these when DynamicFields cannot
    /// be read, so a value a rule hides stays hidden. They stay when the design is unpublished. Null: the design was
    /// published before they were kept.
    /// </summary>
    public IReadOnlyList<JsonElement>? PublishedFields { get; private set; }

    /// <summary>
    /// The DynamicFields displays the design's web pages can use, as they were when it was published: a display changed
    /// later changes nothing readers see until the design is published again. Only kept so far: the pages are still drawn
    /// by the block renderers. Null: not published, published before they were kept, or DynamicFields did not give them.
    /// </summary>
    public IReadOnlyList<PublishedDisplay>? PublishedDisplays { get; private set; }

    public string CreatedBy { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
    public string UpdatedBy { get; private set; } = "";
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Bumped by every change; a concurrency token.</summary>
    public int Version { get; private set; }

    /// <summary>Bumped by every publication; part of the render cache key.</summary>
    public int PublishedVersion { get; private set; }

    /// <summary>The number of the last revision recorded (0: none yet, for a design made before revisions).</summary>
    public int RevisionCount { get; private set; }

    /// <summary>The revisions recorded by the changes since the design was read; saved with it.</summary>
    public IReadOnlyCollection<PostDesignRevision> Recorded => _recorded;

    public static PostDesign Create(int postId, string publicId, string kind, int kindVersion, DesignViews views,
        int? basedOnTemplateId, string by, DateTimeOffset now)
    {
        if (postId <= 0) throw new DomainException(Texts.T("A design is for a post (its id)."));
        if (string.IsNullOrWhiteSpace(by)) throw new DomainException(Texts.T("A design needs its author."));
        if (string.IsNullOrWhiteSpace(publicId) || publicId.Length > PublicIdMaxLength) throw new DomainException(Texts.T("The post has no public id."));
        kind = PostKindKeys.Normalize(kind);
        if (kind.Length == 0 || kind.Length > KindMaxLength) throw new DomainException(Texts.T("The post has no kind."));
        var design = new PostDesign
        {
            PostId = postId,
            PublicId = publicId,
            Kind = kind,
            KindVersion = kindVersion,
            BasedOnTemplateId = basedOnTemplateId,
            Draft = views.Checked(),
            CreatedBy = by,
            CreatedAt = now,
            UpdatedBy = by,
            UpdatedAt = now
        };
        design.Record(DesignRevisionKinds.Created, by, now);
        return design;
    }

    /// <summary>Replaces the whole draft; a save that changes no view records no revision.</summary>
    public void ReplaceDraft(DesignViews views, string by, DateTimeOffset now)
    {
        var before = Draft;
        Baseline();
        Draft = views.Checked();
        Touch(by, now);
        if (!Same(before, Draft)) Record(DesignRevisionKinds.Saved, by, now);
    }

    /// <summary>Arranges one view; an arrangement that changes nothing records no revision.</summary>
    public void Arrange(ViewKind view, ViewDesign design, string by, DateTimeOffset now)
    {
        var before = Draft;
        Baseline();
        Draft = Draft.With(view, design).Checked();
        Touch(by, now);
        if (!Same(before, Draft)) Record(DesignRevisionKinds.Saved, by, now);
    }

    /// <summary>
    /// Takes an earlier revision's views as the new draft (a revision of its own, which says which one it restored). The
    /// published design is untouched: publish again to show it. The kind version stays the design's: the checks then
    /// report what the post's kind no longer has.
    /// </summary>
    public void Restore(PostDesignRevision revision, string by, DateTimeOffset now)
    {
        if (revision.PostDesignId != Id || revision.PostId != PostId) throw new DomainException(Texts.T("The revision is of another design."));
        Baseline();
        // A revision from before 2026-12-08 may hold raw colors, and one from before 2026-12-11 views of schema 1
        // (Checked migrates them: ViewsMigration).
        Draft = PageColors.Migrate(revision.Views).Views.Checked();
        Touch(by, now);
        Record(DesignRevisionKinds.Restored, by, now, restoredFrom: revision.Number);
    }

    /// <summary>A view gets its own copy of what <paramref name="from"/> shows (<see cref="ViewOps.Fork"/>): one revision.</summary>
    public void ForkView(ViewKind view, ViewKind? from, string by, DateTimeOffset now) =>
        ChangeViews(ViewOps.Fork(Draft, view, from), DesignRevisionKinds.Forked, by, now);

    /// <summary>A view follows <paramref name="base"/> again (<see cref="ViewOps.Link"/>): one revision, none when it already does.</summary>
    public void LinkView(ViewKind view, ViewKind @base, string by, DateTimeOffset now) =>
        ChangeViews(ViewOps.Link(Draft, view, @base), DesignRevisionKinds.Linked, by, now);

    /// <summary>
    /// An Own view takes the base's changes named (<see cref="ViewOps.Resync"/>; null: every one without a conflict) and
    /// remembers the base's version now: one revision. <paramref name="ancestor"/> is the base as it was when the view was
    /// copied, from the revisions (null: not found).
    /// </summary>
    public void ResyncView(ViewKind view, ViewDesign? ancestor, IReadOnlyCollection<string>? changes, string by, DateTimeOffset now) =>
        ChangeViews(ViewOps.Resync(Draft, view, ancestor, changes), DesignRevisionKinds.Resynced, by, now);

    private void ChangeViews(DesignViews views, string kind, string by, DateTimeOffset now)
    {
        if (Same(Draft, views)) return;
        Baseline();
        Draft = views;
        Touch(by, now);
        Record(kind, by, now);
    }

    /// <summary>
    /// Takes an imported file's views as the new draft (a revision of its own, also when they are the same). The published
    /// design is untouched.
    /// </summary>
    public void Import(DesignViews views, string by, DateTimeOffset now)
    {
        Baseline();
        Draft = views.Checked();
        BasedOnTemplateId = null;
        Touch(by, now);
        Record(DesignRevisionKinds.Imported, by, now);
    }

    /// <summary>
    /// Takes a template's views (all, or the ones named), and records the template as the design's base. The template
    /// must be for the post's kind.
    /// </summary>
    public void ApplyTemplate(int templateId, string templateKind, DesignViews template, IReadOnlyCollection<ViewKind>? views, string by, DateTimeOffset now)
    {
        var draft = WithTemplate(Draft, Kind, templateKind, template, views);
        Baseline();
        Draft = draft;
        BasedOnTemplateId = templateId;
        Touch(by, now);
        Record(DesignRevisionKinds.Template, by, now, templateId: templateId);
    }

    /// <summary>
    /// The draft a template would make (<see cref="ApplyTemplate"/>, and its dry run, which saves nothing): the
    /// template's views (all, or the ones named) in place of the draft's, checked. The template must be for
    /// <paramref name="kind"/>, the design's kind.
    /// </summary>
    public static DesignViews WithTemplate(DesignViews draft, string kind, string templateKind, DesignViews template, IReadOnlyCollection<ViewKind>? views)
    {
        if (PostKindKeys.Normalize(templateKind) != kind) throw new DomainException(Texts.T("The template is for '{0}', the post is a '{1}'.", templateKind, kind));
        var applied = TemplateViews(views);
        foreach (var view in applied)
        {
            // An Own view whose base is not taken with it was copied from the template's base: it takes this post's base
            // version (the views migration fills it in), so a re-sync compares with the base it now sits beside.
            var design = template[view];
            draft = draft.With(view, design is { Mode: ViewMode.Own, Base: { } b } && !applied.Contains(b) ? design with { BaseVersion = null } : design);
        }
        return draft.Checked();
    }

    /// <summary>The views a template is applied to: the ones named, else all four.</summary>
    public static IReadOnlyCollection<ViewKind> TemplateViews(IReadOnlyCollection<ViewKind>? views) => views is { Count: > 0 } ? views : ViewKinds.All;

    /// <summary>The kind <see cref="Follow"/> would take: the post's, when it is a key, else <paramref name="current"/>.</summary>
    public static string FollowedKind(string current, string? postKind)
    {
        var kind = PostKindKeys.Normalize(postKind);
        return kind.Length is > 0 and <= KindMaxLength ? kind : current;
    }

    /// <summary>
    /// Takes the post's kind as Content gives it now. A design made before Content named the kind (<c>postKind</c>) may
    /// hold its document's root field instead. Not a change of its own: call it with the change that saves the design.
    /// </summary>
    public void Follow(string postKind) => Kind = FollowedKind(Kind, postKind);

    /// <summary>The kind version moved on in Content (the post was saved against a newer version).</summary>
    public void Rebase(int kindVersion, string by, DateTimeOffset now)
    {
        if (kindVersion == KindVersion) return;
        KindVersion = kindVersion;
        Touch(by, now);
    }

    /// <summary>
    /// Publishes the draft as it is now. The caller ran the checks and found no errors; <paramref name="pins"/> are the
    /// revisions of the contents those checks saw, and <paramref name="fields"/> the field versions to keep with them
    /// (<see cref="PublishedFields"/>); <paramref name="displays"/> are the displays to keep (<see cref="PublishedDisplays"/>).
    /// </summary>
    public void Publish(IReadOnlyDictionary<string, int> pins, IReadOnlyDictionary<string, string> nodeIds, string by, DateTimeOffset now,
        IReadOnlyList<JsonElement>? fields = null, IReadOnlyList<PublishedDisplay>? displays = null)
    {
        Baseline();
        PublishedVersion++;
        Published = new PublishedDesign(PublishedVersion, Draft, KindVersion, new Dictionary<string, int>(pins),
            new Dictionary<string, string>(nodeIds), by, now);
        PublishedFields = fields;
        PublishedDisplays = displays;
        Touch(by, now);
        Record(DesignRevisionKinds.Published, by, now, publishedVersion: PublishedVersion);
    }

    /// <summary>
    /// Keeps the field versions (<see cref="PublishedFields"/>) with a design that is published already, without
    /// publishing it again. Nobody's work changes: the design's version stays and no revision is recorded.
    /// </summary>
    public void KeepFields(IReadOnlyList<JsonElement> fields)
    {
        if (Published is null) throw new DomainException(Texts.T("The design is not published."));
        PublishedFields = fields;
    }

    public void Unpublish(string by, DateTimeOffset now)
    {
        if (Published is null) throw new DomainException(Texts.T("The design is not published."));
        Published = null;
        PublishedDisplays = null;
        Touch(by, now);
    }

    /// <summary>
    /// Maps the raw page colors of the draft and the published design to theme tokens (<see cref="PageColors"/>). The
    /// draft records a revision as a save does; the published design keeps its version (what it shows is the same
    /// arrangement, now in theme colors). Returns what moved, the draft's first, then the published one's.
    /// </summary>
    public (IReadOnlyList<ColorMove> Draft, IReadOnlyList<ColorMove> Published) MigrateColors(string by, DateTimeOffset now)
    {
        var (draft, draftMoves) = PageColors.Migrate(Draft);
        IReadOnlyList<ColorMove> publishedMoves = [];
        if (draftMoves.Count == 0 && (Published is null || !PageColors.Holds(Published.Views))) return ([], []);
        Baseline();
        if (Published is { } published && PageColors.Holds(published.Views))
        {
            (var views, publishedMoves) = PageColors.Migrate(published.Views);
            Published = published with { Views = views.Checked() };
        }
        if (draftMoves.Count > 0)
        {
            Draft = draft.Checked();
            Record(DesignRevisionKinds.Saved, by, now);
        }
        Touch(by, now);
        return (draftMoves, publishedMoves);
    }

    private void Record(string kind, string by, DateTimeOffset now, int? publishedVersion = null, int? restoredFrom = null, int? templateId = null) =>
        _recorded.Add(PostDesignRevision.Of(this, ++RevisionCount, kind, Draft, Version, by, now, publishedVersion, restoredFrom, templateId));

    /// <summary>
    /// A design made before revisions has none: its first change starts the history with the state it had, the published
    /// design (when there is one) and then the draft (when it differs), so a diff and a restore reach back to them.
    /// </summary>
    private void Baseline()
    {
        if (RevisionCount > 0) return;
        if (Published is { } published)
            _recorded.Add(PostDesignRevision.Of(this, ++RevisionCount, DesignRevisionKinds.Published, published.Views, Version,
                published.PublishedBy, published.PublishedAt, publishedVersion: published.DesignVersion));
        if (Published is null || !Same(Published.Views, Draft))
            _recorded.Add(PostDesignRevision.Of(this, ++RevisionCount, DesignRevisionKinds.Saved, Draft, Version, UpdatedBy, UpdatedAt));
    }

    /// <summary>The same views, compared as stored (JSON).</summary>
    public static bool Same(DesignViews a, DesignViews b) =>
        ReferenceEquals(a, b) || JsonSerializer.Serialize(a, Json) == JsonSerializer.Serialize(b, Json);

    private void Touch(string by, DateTimeOffset now)
    {
        UpdatedBy = by;
        UpdatedAt = now;
        Version++;
    }
}
