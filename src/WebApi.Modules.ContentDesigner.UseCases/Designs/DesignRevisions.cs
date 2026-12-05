using System.Globalization;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate.Specifications;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

/// <summary>
/// One revision of a post's design, without its views. <see cref="Live"/>: the public pages show it (the design's
/// current publication). <see cref="Current"/>: the newest revision, which is the draft.
/// </summary>
public sealed record DesignRevisionDto(int Number, string Kind, int KindVersion, int DesignVersion, int? PublishedVersion,
    int? RestoredFrom, int? TemplateId, string By, DateTimeOffset At, bool Live, bool Current)
{
    public static DesignRevisionDto From(DesignRevisionHead r, PostDesign design) =>
        new(r.Number, r.Kind, r.KindVersion, r.DesignVersion, r.PublishedVersion, r.RestoredFrom, r.TemplateId, r.By, r.At,
            r.PublishedVersion is { } published && design.Published?.DesignVersion == published, r.Number == design.RevisionCount);

    public static DesignRevisionDto From(PostDesignRevision r, PostDesign design) =>
        From(new DesignRevisionHead(r.Id, r.Number, r.Kind, r.KindVersion, r.DesignVersion, r.PublishedVersion, r.RestoredFrom,
            r.TemplateId, r.By, r.At), design);
}

/// <summary>A revision with its four views (the "Raw" tab shows their JSON).</summary>
public sealed record DesignRevisionDetailDto(DesignRevisionDto Revision, DesignViews Views);

/// <summary>One page of a design's revisions, the newest first; <see cref="Total"/> counts the revisions kept.</summary>
public sealed record DesignRevisionPage(IReadOnlyList<DesignRevisionDto> Items, int Page, int PageSize, int Total);

/// <summary>
/// One side of a diff. <see cref="Source"/>: <c>revision</c> (then <see cref="Revision"/> is its number), <c>draft</c>
/// (the stored draft) or <c>published</c> (what the public pages show).
/// </summary>
public sealed record DesignSideDto(string Source, int? Revision, string? Kind, int? DesignVersion, string? By, DateTimeOffset? At);

/// <summary>
/// What changed in a post's design between two states, view by view (Mobile, Tablet, Desktop, AMP).
/// <see cref="Subject"/> is always <c>design</c>, so a window that lists Content's diff of the post beside it tells them
/// apart. The JSON shape is described in the README ("Design revisions").
/// </summary>
public sealed record DesignDiffDto(string Subject, int PostId, DesignSideDto From, DesignSideDto To, string? FormatBefore,
    string? FormatAfter, IReadOnlyList<ViewDiff> Views, bool Changed);

/// <summary>A command that changes a post's design and so may record a revision (the retention runs after it).</summary>
public interface IChangesDesign
{
    int PostId { get; }
}

/// <summary>A side of a diff named by the caller: a revision number, <c>draft</c> or <c>published</c>.</summary>
public static class DesignSides
{
    public const string Draft = "draft";
    public const string Published = "published";
    public const string Revision = "revision";

    public static bool IsSide(string? text) =>
        text is null || text is Draft or Published || (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0);
}

/// <summary>The revisions of a post's design, the newest first.</summary>
public sealed record ListDesignRevisionsQuery(int PostId, int Page = 1, int PageSize = 20) : IQuery<Result<DesignRevisionPage>>;

public sealed class ListDesignRevisionsHandler(IReadRepository<PostDesign> designs, IReadRepository<PostDesignRevision> revisions,
    IOptions<ContentDesignerOptions> options) : IQueryHandler<ListDesignRevisionsQuery, Result<DesignRevisionPage>>
{
    public async ValueTask<Result<DesignRevisionPage>> Handle(ListDesignRevisionsQuery query, CancellationToken ct)
    {
        var paging = DesignResults.CheckPage(query.Page, query.PageSize, options.Value.MaxPageSize);
        if (!paging.IsSuccess) return paging.As<DesignRevisionPage>();
        if (await designs.FirstOrDefaultAsync(new DesignByPostSpec(query.PostId), ct) is not { } design)
            return Result<DesignRevisionPage>.NotFound(DesignResults.NoDesign(query.PostId));
        var heads = await revisions.ListAsync(new RevisionHeadsPageSpec(query.PostId, query.Page, query.PageSize), ct);
        var total = await revisions.CountAsync(new RevisionsOfPostSpec(query.PostId), ct);
        return new DesignRevisionPage([.. heads.Select(h => DesignRevisionDto.From(h, design))], query.Page, query.PageSize, total);
    }
}

/// <summary>One revision of a post's design, with its views.</summary>
public sealed record GetDesignRevisionQuery(int PostId, int Number) : IQuery<Result<DesignRevisionDetailDto>>;

public sealed class GetDesignRevisionHandler(IReadRepository<PostDesign> designs, IReadRepository<PostDesignRevision> revisions)
    : IQueryHandler<GetDesignRevisionQuery, Result<DesignRevisionDetailDto>>
{
    public async ValueTask<Result<DesignRevisionDetailDto>> Handle(GetDesignRevisionQuery query, CancellationToken ct)
    {
        if (await designs.FirstOrDefaultAsync(new DesignByPostSpec(query.PostId), ct) is not { } design)
            return Result<DesignRevisionDetailDto>.NotFound(DesignResults.NoDesign(query.PostId));
        if (await revisions.FirstOrDefaultAsync(new RevisionByNumberSpec(query.PostId, query.Number), ct) is not { } revision)
            return Result<DesignRevisionDetailDto>.NotFound(DesignRevisionResults.NoRevision(query.PostId, query.Number));
        return new DesignRevisionDetailDto(DesignRevisionDto.From(revision, design), revision.Views);
    }
}

/// <summary>
/// The changes between two states of a post's design. <see cref="From"/> and <see cref="To"/> are a revision number,
/// <c>draft</c> or <c>published</c>. By default <see cref="To"/> is the draft, and <see cref="From"/> the revision before
/// <see cref="To"/> (for the draft: the published design when there is one, else the revision before the newest).
/// </summary>
public sealed record DiffDesignQuery(int PostId, string? From = null, string? To = null) : IQuery<Result<DesignDiffDto>>;

public sealed class DiffDesignHandler(IReadRepository<PostDesign> designs, IReadRepository<PostDesignRevision> revisions)
    : IQueryHandler<DiffDesignQuery, Result<DesignDiffDto>>
{
    public async ValueTask<Result<DesignDiffDto>> Handle(DiffDesignQuery query, CancellationToken ct)
    {
        if (!DesignSides.IsSide(query.From)) return Result<DesignDiffDto>.Invalid(DesignRevisionResults.BadSide("from", query.From!));
        if (!DesignSides.IsSide(query.To)) return Result<DesignDiffDto>.Invalid(DesignRevisionResults.BadSide("to", query.To!));
        if (await designs.FirstOrDefaultAsync(new DesignByPostSpec(query.PostId), ct) is not { } design)
            return Result<DesignDiffDto>.NotFound(DesignResults.NoDesign(query.PostId));

        var toName = query.To ?? DesignSides.Draft;
        var fromName = query.From ?? DefaultFrom(design, toName);
        if (fromName is null)
            return Result<DesignDiffDto>.NotFound(Texts.T("The design of post {0} has no earlier state to compare with.", query.PostId));

        var to = await SideAsync(design, toName, ct);
        if (!to.IsSuccess) return to.ToFailure().As<DesignDiffDto>();
        var from = await SideAsync(design, fromName, ct);
        if (!from.IsSuccess) return from.ToFailure().As<DesignDiffDto>();

        var diff = DesignDiffer.Compare(from.Value.Views, to.Value.Views);
        return new DesignDiffDto("design", design.PostId, from.Value.Side, to.Value.Side, diff.FormatBefore, diff.FormatAfter, diff.Views, diff.Changed);
    }

    private static string? DefaultFrom(PostDesign design, string to)
    {
        if (to == DesignSides.Draft)
        {
            if (design.Published is not null) return DesignSides.Published;
            return design.RevisionCount > 1 ? (design.RevisionCount - 1).ToString(CultureInfo.InvariantCulture) : null;
        }
        if (to == DesignSides.Published) return design.RevisionCount > 0 ? design.RevisionCount.ToString(CultureInfo.InvariantCulture) : null;
        var number = int.Parse(to, CultureInfo.InvariantCulture);
        return number > 1 ? (number - 1).ToString(CultureInfo.InvariantCulture) : null;
    }

    private async Task<Result<(DesignSideDto Side, DesignViews Views)>> SideAsync(PostDesign design, string name, CancellationToken ct)
    {
        switch (name)
        {
            case DesignSides.Draft:
                return (new DesignSideDto(DesignSides.Draft, null, null, design.Version, design.UpdatedBy, design.UpdatedAt), design.Draft);
            case DesignSides.Published:
                return design.Published is { } published
                    ? (new DesignSideDto(DesignSides.Published, null, DesignRevisionKinds.Published, published.DesignVersion, published.PublishedBy,
                        published.PublishedAt), published.Views)
                    : Result<(DesignSideDto, DesignViews)>.NotFound(Texts.T("The design of post {0} is not published.", design.PostId));
        }
        var number = int.Parse(name, CultureInfo.InvariantCulture);
        return await revisions.FirstOrDefaultAsync(new RevisionByNumberSpec(design.PostId, number), ct) is { } revision
            ? (new DesignSideDto(DesignSides.Revision, revision.Number, revision.Kind, revision.DesignVersion, revision.By, revision.At), revision.Views)
            : Result<(DesignSideDto, DesignViews)>.NotFound(DesignRevisionResults.NoRevision(design.PostId, number));
    }
}

/// <summary>
/// Restores an earlier revision as the new draft (a revision of its own); the published design stays until the next
/// publication. <see cref="Version"/> is the design version the caller read: 409 when it moved on, and 409 when the draft
/// already is that revision.
/// </summary>
public sealed record RestoreDesignRevisionCommand(int PostId, int Number, int Version) : ICommand<Result<PostDesignDto>>, IChangesDesign;

public sealed class RestoreDesignRevisionHandler(IRepository<PostDesign> designs, IReadRepository<PostDesignRevision> revisions,
    IAccessScopes access, DesignRights rights, TimeProvider clock) : ICommandHandler<RestoreDesignRevisionCommand, Result<PostDesignDto>>
{
    public async ValueTask<Result<PostDesignDto>> Handle(RestoreDesignRevisionCommand command, CancellationToken ct)
    {
        if (await revisions.FirstOrDefaultAsync(new RevisionByNumberSpec(command.PostId, command.Number), ct) is not { } revision)
            return Result<PostDesignDto>.NotFound(DesignRevisionResults.NoRevision(command.PostId, command.Number));
        Result? refused = null;
        var result = await DesignEdits.EditAsync(designs, access, rights, ContentDesignerPermissions.Arrange, command.PostId, command.Version,
            (design, me) =>
            {
                if (PostDesign.Same(design.Draft, revision.Views))
                    refused = Result.Conflict(Texts.T("The draft is already revision {0}; nothing to restore.", command.Number));
                else design.Restore(revision, me, clock.GetUtcNow());
            }, ct, refuse: () => refused);
        return result;
    }
}

/// <summary>
/// Drops the revisions the settings no longer keep: all but the newest <see cref="ContentDesignerOptions.DesignRevisionsKept"/>,
/// except the newest <see cref="ContentDesignerOptions.PublishedDesignRevisionsKept"/> publications (the live one among them).
/// </summary>
public sealed class DesignRevisionRetention(IRepository<PostDesignRevision> revisions, IOptions<ContentDesignerOptions> options)
{
    /// <summary>The revision ids to drop, from the keys the newest first.</summary>
    public static IReadOnlyList<int> Dropped(IReadOnlyList<RevisionKey> newestFirst, int kept, int publishedKept)
    {
        kept = Math.Max(1, kept);
        publishedKept = Math.Max(1, publishedKept);
        var keptPublished = newestFirst.Where(k => k.Kind == DesignRevisionKinds.Published).Take(publishedKept).Select(k => k.Id).ToHashSet();
        return [.. newestFirst.Skip(kept).Where(k => !keptPublished.Contains(k.Id)).Select(k => k.Id)];
    }

    public async Task PruneAsync(int designId, CancellationToken ct)
    {
        var keys = await revisions.ListAsync(new RevisionKeysSpec(designId), ct);
        var dropped = Dropped(keys, options.Value.DesignRevisionsKept, options.Value.PublishedDesignRevisionsKept);
        if (dropped.Count > 0) await revisions.DeleteRangeAsync(new RevisionsByIdSpec(dropped), ct);
    }
}

public static class DesignRevisionResults
{
    public static string NoRevision(int postId, int number) => Texts.T("The design of post {0} has no revision {1} (or it is no longer kept).", postId, number);

    public static ValidationError BadSide(string field, string value) =>
        new(field, Texts.T("'{0}' is not a revision number, 'draft' or 'published'.", value));
}
