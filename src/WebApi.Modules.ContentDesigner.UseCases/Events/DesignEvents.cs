using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Events;

/// <summary>
/// The data of <c>contentdesigner.design-published.v1</c>: what the anonymous render routes answer for a post changed,
/// because its design was published or the published design was taken away. Ids only; the module has no contracts
/// package, so each consumer keeps its own copy of this shape.
/// <para>It says nothing about the post itself: a design may be published before Content publishes the post, and stays
/// published after Content takes the post down. A consumer asks Content whether the post is published now, and reads the
/// render routes again, rather than acting on the event's data.</para>
/// </summary>
/// <param name="PostId">Content's post id.</param>
/// <param name="PublicId">The post's public id, which the render routes take.</param>
/// <param name="Change"><see cref="DesignPublicationChanges"/>.</param>
/// <param name="Cultures">
/// The cultures Content listed for the post then (its translations and slugs); empty when it listed none. A design is the
/// same in every culture, so every culture's page changed, the post's own language among them.
/// </param>
/// <param name="Version">The design's version after the change; it only grows for one <see cref="DesignId"/>.</param>
/// <param name="DesignId">The design: one deleted and made anew has another id, and its versions start again.</param>
/// <param name="At">When it happened.</param>
/// <param name="Outputs">
/// Independent views (V2), added later and optional: the distinct web pages the published design has, as the render
/// route's <c>X-Design-Outputs</c> header lists them: <c>["responsive"]</c> (one page for every device), or the web views
/// whose page differs, base first (<c>["mobile", "desktop"]</c>; ask <c>/render/{publicId}?view=</c> for each). AMP is
/// always its own page and never listed. Null when the change is <see cref="DesignPublicationChanges.Withdrawn"/>, and in
/// events sent before it existed: a consumer then reads the header.
/// </param>
public sealed record DesignPublication(int PostId, string PublicId, string Change, IReadOnlyList<string> Cultures, int Version,
    int DesignId, DateTimeOffset At, IReadOnlyList<string>? Outputs = null);

/// <summary>The values of <see cref="DesignPublication.Change"/>.</summary>
public static class DesignPublicationChanges
{
    /// <summary>A design was published: the render routes show it.</summary>
    public const string Published = "published";

    /// <summary>The published design was taken down or deleted: the render routes answer 404.</summary>
    public const string Withdrawn = "withdrawn";
}

/// <summary>
/// Adds the module's integration events to the outbox of the save that makes the change: call before saving the design;
/// the platform sends them once the save commits, and never when it fails.
/// </summary>
public sealed class DesignEvents(IIntegrationEvents events)
{
    public const string DesignPublished = "contentdesigner.design-published.v1";

    /// <param name="design">The design, already changed.</param>
    /// <param name="post">The post as Content showed it to the caller (null: it showed none).</param>
    /// <param name="outputs">The published design's distinct web pages (<see cref="DesignPublication.Outputs"/>).</param>
    public void Published(PostDesign design, ContentPost? post, DateTimeOffset now, IReadOnlyList<string>? outputs = null) =>
        Publish(design, post, DesignPublicationChanges.Published, design.Version, now, outputs);

    public void Withdrawn(PostDesign design, ContentPost? post, DateTimeOffset now) =>
        Publish(design, post, DesignPublicationChanges.Withdrawn, design.Version, now);

    /// <summary>A published design is being deleted: its last event, one version on.</summary>
    public void Deleted(PostDesign design, ContentPost? post, DateTimeOffset now) =>
        Publish(design, post, DesignPublicationChanges.Withdrawn, design.Version + 1, now);

    private void Publish(PostDesign design, ContentPost? post, string change, int version, DateTimeOffset now, IReadOnlyList<string>? outputs = null)
    {
        var cultures = (post?.Translations ?? []).Concat(post?.Slugs?.Keys ?? [])
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.Ordinal)
            .ToList();
        events.Publish(DesignPublished,
            new DesignPublication(design.PostId, design.PublicId, change, cultures, version, design.Id, now, outputs),
            subject: $"post:{design.PostId}", unitPath: post?.UnitPath);
    }
}
