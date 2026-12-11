using soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;

/// <summary>What made a design revision (<see cref="PostDesignRevision.Kind"/>).</summary>
public static class DesignRevisionKinds
{
    /// <summary>The design was made (from a template or the starter).</summary>
    public const string Created = "created";

    /// <summary>The draft was saved (the whole draft, or one view arranged).</summary>
    public const string Saved = "saved";

    /// <summary>A document template's views were taken into the draft.</summary>
    public const string Template = "template";

    /// <summary>The draft was published: the revision holds the views the public pages show.</summary>
    public const string Published = "published";

    /// <summary>An earlier revision was restored as the new draft.</summary>
    public const string Restored = "restored";

    /// <summary>An imported design file's views became the new draft.</summary>
    public const string Imported = "imported";

    /// <summary>A view got its own copy of another view (<see cref="ViewOps.Fork"/>).</summary>
    public const string Forked = "forked";

    /// <summary>A view dropped its own copy and follows a base again (<see cref="ViewOps.Link"/>).</summary>
    public const string Linked = "linked";

    /// <summary>An Own view took changes of its base (<see cref="ViewOps.Resync"/>).</summary>
    public const string Resynced = "resynced";

    public static IReadOnlyList<string> All { get; } = [Created, Saved, Template, Published, Restored, Imported, Forked, Linked, Resynced];
}

/// <summary>
/// One revision of a post's design: the four views as they were after a save, a template taken, a publication or a
/// restore, who made it and when, and the kind version it was made on. Written by <see cref="PostDesign"/> in the same
/// save as the change (never edited afterwards); <see cref="Number"/> counts from 1 per design. Old revisions are pruned
/// by the module's retention settings; the published ones are kept longer.
/// <para>Its own aggregate for reading (the history list, the diff, the restore), so a design never loads its history.</para>
/// </summary>
public sealed class PostDesignRevision : AggregateRoot<int>, ITenantOwned
{
    public const int KindMaxLength = 16;

    private PostDesignRevision() { } // EF Core

    public string TenantId { get; set; } = "";

    /// <summary>The design (<see cref="PostDesign"/>'s id).</summary>
    public int PostDesignId { get; private set; }

    /// <summary>Content's post id, so the history is found by the post.</summary>
    public int PostId { get; private set; }

    /// <summary>1, 2, 3… per design.</summary>
    public int Number { get; private set; }

    /// <summary><see cref="DesignRevisionKinds"/>.</summary>
    public string Kind { get; private set; } = DesignRevisionKinds.Saved;

    /// <summary>The four views, as they were.</summary>
    public DesignViews Views { get; private set; } = DesignViews.Starter;

    /// <summary>The version of the post's kind the views were made on.</summary>
    public int KindVersion { get; private set; }

    /// <summary>The design's version after the change (<see cref="PostDesign.Version"/>).</summary>
    public int DesignVersion { get; private set; }

    /// <summary>For a publication: the published version it made (<see cref="PublishedDesign.DesignVersion"/>).</summary>
    public int? PublishedVersion { get; private set; }

    /// <summary>For a restore: the revision number restored.</summary>
    public int? RestoredFrom { get; private set; }

    /// <summary>For a template taken: the document template's id.</summary>
    public int? TemplateId { get; private set; }

    public string By { get; private set; } = "";
    public DateTimeOffset At { get; private set; }

    internal static PostDesignRevision Of(PostDesign design, int number, string kind, DesignViews views, int designVersion, string by,
        DateTimeOffset at, int? publishedVersion = null, int? restoredFrom = null, int? templateId = null) => new()
    {
        TenantId = design.TenantId,
        PostDesignId = design.Id,
        PostId = design.PostId,
        Number = number,
        Kind = kind,
        Views = views,
        KindVersion = design.KindVersion,
        DesignVersion = designVersion,
        PublishedVersion = publishedVersion,
        RestoredFrom = restoredFrom,
        TemplateId = templateId,
        By = by,
        At = at
    };
}
