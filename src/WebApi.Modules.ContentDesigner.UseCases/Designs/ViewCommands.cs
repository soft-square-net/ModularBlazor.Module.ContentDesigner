using soft.square.net.WebApi.Modules.ContentDesigner.Core;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate.Specifications;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

// The view commands of the independent views plan (V1): fork, link and re-sync. Each is one revision of the design, and
// one undo step in the studio (it takes the answer as one change, as for apply-template).

/// <summary>
/// Give a view its own copy of what <see cref="From"/> shows (null: the view it is Linked to), remembering that base and
/// its version («نسخ مستقل»). 409 when the view has its own design already and no view is named.
/// </summary>
public sealed record ForkViewCommand(int PostId, ViewKind View, int Version, ViewKind? From = null) : ICommand<Result<PostDesignDto>>, IChangesDesign;

public sealed class ForkViewHandler(IRepository<PostDesign> designs, IAccessScopes access, DesignRights rights, TimeProvider clock)
    : ICommandHandler<ForkViewCommand, Result<PostDesignDto>>
{
    public ValueTask<Result<PostDesignDto>> Handle(ForkViewCommand command, CancellationToken ct) =>
        DesignEdits.EditAsync(designs, access, rights, ContentDesignerPermissions.Arrange, command.PostId, command.Version,
            (design, me) => design.ForkView(command.View, command.From, me, clock.GetUtcNow()), ct, also: ContentDesignerPermissions.Views);
}

/// <summary>
/// A view drops its own copy and follows <see cref="Base"/> («ربط»); the views Linked to it follow along. 409 when the base
/// follows the view (a loop). Linking a view to the base it follows already changes nothing.
/// </summary>
public sealed record LinkViewCommand(int PostId, ViewKind View, int Version, ViewKind Base) : ICommand<Result<PostDesignDto>>, IChangesDesign;

public sealed class LinkViewHandler(IRepository<PostDesign> designs, IAccessScopes access, DesignRights rights, TimeProvider clock)
    : ICommandHandler<LinkViewCommand, Result<PostDesignDto>>
{
    public ValueTask<Result<PostDesignDto>> Handle(LinkViewCommand command, CancellationToken ct) =>
        DesignEdits.EditAsync(designs, access, rights, ContentDesignerPermissions.Arrange, command.PostId, command.Version,
            (design, me) => design.LinkView(command.View, command.Base, me, clock.GetUtcNow()), ct, also: ContentDesignerPermissions.Views);
}

/// <summary>
/// The 3-way comparison a re-sync of an Own view offers («مزامنة مع الأساس»): the base when the view was copied, the base
/// now and the view (<see cref="ViewResync"/>). Reads the draft; 409 when the view is Linked or has no base.
/// </summary>
public sealed record CompareViewWithBaseQuery(int PostId, ViewKind View) : IQuery<Result<ViewResync>>;

public sealed class CompareViewWithBaseHandler(IReadRepository<PostDesign> designs, IReadRepository<PostDesignRevision> revisions)
    : IQueryHandler<CompareViewWithBaseQuery, Result<ViewResync>>
{
    public async ValueTask<Result<ViewResync>> Handle(CompareViewWithBaseQuery query, CancellationToken ct)
    {
        if (await designs.FirstOrDefaultAsync(new DesignByPostSpec(query.PostId), ct) is not { } design)
            return Result<ViewResync>.NotFound(DesignResults.NoDesign(query.PostId));
        var ancestor = await ViewAncestors.FindAsync(revisions, design, query.View, ct);
        return ViewOps.Compare(design.Draft, query.View, ancestor);
    }
}

/// <summary>
/// Re-sync an Own view with its base: apply the base's changes named by <see cref="Changes"/> (their ids from the
/// comparison; null: every one without a conflict), and remember the base's version now, so the changes left out are
/// declined. 409 when a change id is not (or no longer) offered.
/// </summary>
public sealed record ResyncViewCommand(int PostId, ViewKind View, int Version, IReadOnlyList<string>? Changes = null) : ICommand<Result<PostDesignDto>>, IChangesDesign;

public sealed class ResyncViewHandler(IRepository<PostDesign> designs, IReadRepository<PostDesignRevision> revisions, IAccessScopes access,
    DesignRights rights, TimeProvider clock)
    : ICommandHandler<ResyncViewCommand, Result<PostDesignDto>>
{
    public async ValueTask<Result<PostDesignDto>> Handle(ResyncViewCommand command, CancellationToken ct)
    {
        // The ancestor is looked up first, from the design as it is now; the edit then checks the version the caller read.
        var current = await designs.FirstOrDefaultAsync(new DesignByPostSpec(command.PostId), ct);
        var ancestor = current is null ? null : await ViewAncestors.FindAsync(revisions, current, command.View, ct);
        return await DesignEdits.EditAsync(designs, access, rights, ContentDesignerPermissions.Arrange, command.PostId, command.Version,
            (design, me) => design.ResyncView(command.View, ancestor, command.Changes, me, clock.GetUtcNow()), ct, also: ContentDesignerPermissions.Views);
    }
}

/// <summary>Finds the base of an Own view as it was when the view was copied, by its version, in the design's revisions.</summary>
public static class ViewAncestors
{
    /// <summary>
    /// The base's arrangement whose version is the view's <c>baseVersion</c>: from the newest revision that holds it (or the
    /// published design). Null when the view has no base version, or no revision kept holds it.
    /// </summary>
    public static async Task<ViewDesign?> FindAsync(IReadRepository<PostDesignRevision> revisions, PostDesign design, ViewKind view, CancellationToken ct)
    {
        if (design.Draft[view] is not { Mode: ViewMode.Own, Base: { } @base, BaseVersion: { } version }) return null;
        var candidates = new List<DesignViews> { design.Draft };
        if (design.Published is { } published) candidates.Add(published.Views);
        candidates.AddRange((await revisions.ListAsync(new RevisionsOfPostSpec(design.PostId), ct))
            .Where(r => r.PostDesignId == design.Id).OrderByDescending(r => r.Number).Select(r => r.Views));
        return Find(candidates, @base, version);
    }

    /// <summary>The first arrangement of <paramref name="base"/> among the candidates whose version is <paramref name="version"/>.</summary>
    public static ViewDesign? Find(IEnumerable<DesignViews> candidates, ViewKind @base, string version)
    {
        foreach (var views in candidates)
        {
            ViewDesign shown;
            try { shown = views.Resolve(@base); }
            catch (DomainException) { continue; }
            if (ViewsMigration.VersionOf(shown) == version) return shown;
        }
        return null;
    }
}
