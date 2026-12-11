using soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Web.Designs;

// The view commands of a post's design (independent views, V1), under /posts/{postId}/design/views/{view}: fork, link and
// re-sync. Each answers the design as it is after the change: one revision, and one undo step in the studio.

/// <summary>POST /posts/{postId}/design/views/{view}/fork: the view gets its own copy of what a view shows.</summary>
public sealed class ForkView : IEndpoint
{
    /// <param name="Version">The design's version the caller read.</param>
    /// <param name="From">The view to copy (null: the view it is Linked to).</param>
    public sealed record ForkRequest(int Version, ViewKind? From = null);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPost("/posts/{postId:int}/design/views/{view}/fork", HandleAsync)
            .RequirePermission(ContentDesignerPermissions.Views, ContentDesignerPermissions.Arrange)
            .WithName("ContentDesigner_ForkView")
            .WithSummary("Give a view (mobile, tablet, desktop, amp) its own copy of what 'from' shows (default: the view it is linked to); it remembers that base and its version. 409 if it has its own design and no 'from' is named.");

    private static async Task<Results<Ok<PostDesignDto>, ProblemHttpResult>> HandleAsync(int postId, string view, ForkRequest request, ISender sender, CancellationToken ct) =>
        !ViewKinds.TryParse(view, out var kind)
            ? Problems.UnknownView(view)
            : (await sender.Send(new ForkViewCommand(postId, kind, request.Version, request.From), ct)).ToOkResult();
}

/// <summary>POST /posts/{postId}/design/views/{view}/link: the view drops its own copy and follows a base.</summary>
public sealed class LinkView : IEndpoint
{
    /// <param name="Version">The design's version the caller read.</param>
    /// <param name="Base">The view to follow.</param>
    public sealed record LinkRequest(int Version, ViewKind Base);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPost("/posts/{postId:int}/design/views/{view}/link", HandleAsync)
            .RequirePermission(ContentDesignerPermissions.Views, ContentDesignerPermissions.Arrange)
            .WithName("ContentDesigner_LinkView")
            .WithSummary("A view drops its own copy and follows 'base' live; the views linked to it follow along. 409 if 'base' follows the view (a loop).");

    private static async Task<Results<Ok<PostDesignDto>, ProblemHttpResult>> HandleAsync(int postId, string view, LinkRequest request, ISender sender, CancellationToken ct) =>
        !ViewKinds.TryParse(view, out var kind)
            ? Problems.UnknownView(view)
            : (await sender.Send(new LinkViewCommand(postId, kind, request.Version, request.Base), ct)).ToOkResult();
}

/// <summary>GET /posts/{postId}/design/views/{view}/resync: the 3-way comparison of an Own view with its base.</summary>
public sealed class CompareViewWithBase : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/posts/{postId:int}/design/views/{view}/resync", HandleAsync)
            .RequirePermission(ContentDesignerPermissions.Read)
            .WithName("ContentDesigner_CompareViewWithBase")
            .WithSummary("The base's changes since an own view was copied (base then, base now and the view: a 3-way comparison), each with the id a re-sync applies it by. 409 if the view is linked or has no base.");

    private static async Task<Results<Ok<ViewResync>, ProblemHttpResult>> HandleAsync(int postId, string view, ISender sender, CancellationToken ct) =>
        !ViewKinds.TryParse(view, out var kind)
            ? Problems.UnknownView(view)
            : (await sender.Send(new CompareViewWithBaseQuery(postId, kind), ct)).ToOkResult();
}

/// <summary>POST /posts/{postId}/design/views/{view}/resync: apply the base's changes picked to an Own view.</summary>
public sealed class ResyncView : IEndpoint
{
    /// <param name="Version">The design's version the caller read.</param>
    /// <param name="Changes">The ids of the changes to apply (from the comparison); null: every one without a conflict.</param>
    public sealed record ResyncRequest(int Version, IReadOnlyList<string>? Changes = null);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPost("/posts/{postId:int}/design/views/{view}/resync", HandleAsync)
            .RequirePermission(ContentDesignerPermissions.Views, ContentDesignerPermissions.Arrange)
            .WithName("ContentDesigner_ResyncView")
            .WithSummary("Re-sync an own view with its base: apply the base's changes named (null: all without a conflict) and take the base's version now, so the others are declined.");

    private static async Task<Results<Ok<PostDesignDto>, ProblemHttpResult>> HandleAsync(int postId, string view, ResyncRequest request, ISender sender, CancellationToken ct) =>
        !ViewKinds.TryParse(view, out var kind)
            ? Problems.UnknownView(view)
            : (await sender.Send(new ResyncViewCommand(postId, kind, request.Version, request.Changes), ct)).ToOkResult();
}
