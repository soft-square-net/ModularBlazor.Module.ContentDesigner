using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Web.Designs;

// The history of a post's design, under /posts/{postId}/design: its revisions, the diff of two states, the restore.

/// <summary>GET /posts/{postId}/design/revisions?page=&amp;pageSize=: the revisions, the newest first.</summary>
public sealed class ListRevisions : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/posts/{postId:int}/design/revisions", HandleAsync)
            .RequirePermission(ContentDesignerPermissions.Read)
            .WithName("ContentDesigner_ListDesignRevisions")
            .WithSummary("The revisions of a post's design (each save, template taken, publication and restore), the newest first, without their views.");

    private static async Task<Results<Ok<DesignRevisionPage>, ProblemHttpResult>> HandleAsync(int postId, ISender sender, CancellationToken ct,
        int page = 1, int pageSize = 20) =>
        (await sender.Send(new ListDesignRevisionsQuery(postId, page, pageSize), ct)).ToOkResult();
}

/// <summary>GET /posts/{postId}/design/revisions/{number}: one revision with its four views.</summary>
public sealed class GetRevision : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/posts/{postId:int}/design/revisions/{number:int}", HandleAsync)
            .RequirePermission(ContentDesignerPermissions.Read)
            .WithName("ContentDesigner_GetDesignRevision")
            .WithSummary("One revision of a post's design, with its four views.");

    private static async Task<Results<Ok<DesignRevisionDetailDto>, ProblemHttpResult>> HandleAsync(int postId, int number, ISender sender, CancellationToken ct) =>
        (await sender.Send(new GetDesignRevisionQuery(postId, number), ct)).ToOkResult();
}

/// <summary>GET /posts/{postId}/design/diff?from=&amp;to=: what changed between two states, view by view.</summary>
public sealed class DiffDesign : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/posts/{postId:int}/design/diff", HandleAsync)
            .RequirePermission(ContentDesignerPermissions.Read)
            .WithName("ContentDesigner_DiffDesign")
            .WithSummary("The changes between two states of a post's design (a revision number, 'draft' or 'published'), per view: regions and placements added, removed, moved, hidden or shown, spans, tokens, displays, node overrides. By default the draft against the published design, else against the revision before.");

    private static async Task<Results<Ok<DesignDiffDto>, ProblemHttpResult>> HandleAsync(int postId, ISender sender, CancellationToken ct,
        string? from = null, string? to = null) =>
        (await sender.Send(new DiffDesignQuery(postId, from, to), ct)).ToOkResult();
}

/// <summary>POST /posts/{postId}/design/revisions/{number}/restore: an earlier revision as the new draft.</summary>
public sealed class RestoreRevision : IEndpoint
{
    public sealed record RestoreRequest(int Version);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPost("/posts/{postId:int}/design/revisions/{number:int}/restore", HandleAsync)
            .RequirePermission(ContentDesignerPermissions.Arrange)
            .WithName("ContentDesigner_RestoreDesignRevision")
            .WithSummary("Restore a revision as the new draft (a revision of its own); the published design stays until the next publication. 409 if the design changed since 'version' or the draft already is that revision.");

    private static async Task<Results<Ok<PostDesignDto>, ProblemHttpResult>> HandleAsync(int postId, int number, RestoreRequest request, ISender sender,
        CancellationToken ct) =>
        (await sender.Send(new RestoreDesignRevisionCommand(postId, number, request.Version), ct)).ToOkResult();
}
