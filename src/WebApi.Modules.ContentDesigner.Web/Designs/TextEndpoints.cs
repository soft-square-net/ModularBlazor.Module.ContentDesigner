using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Web.Designs;

/// <summary>
/// PUT /posts/{postId}/text: one plain text value edited in place on the studio's canvas, saved through Content (which
/// decides who may edit it). Reading the post is enough here: Content refuses a caller who may not edit the value.
/// </summary>
public sealed class EditText : IEndpoint
{
    /// <summary>
    /// The part (<c>prop:{key}</c> or <c>content:{id}</c>), the value's key for a content, the new text, the text the studio
    /// showed before the edit (a different one in Content is a conflict), and the culture the workspace is answered in.
    /// </summary>
    public sealed record TextEdit(string Part, string? Key, string Text, string? Expected = null, string? Culture = null);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPut("/posts/{postId:int}/text", HandleAsync)
            .RequirePermission(ContentDesignerPermissions.Read)
            .WithName("ContentDesigner_EditText")
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .WithSummary("Edit one plain text value of the post or of one of its contents, through Content (409 when it changed meanwhile). Returns the workspace.");

    private static async Task<Results<Ok<WorkspaceDto>, ProblemHttpResult>> HandleAsync(int postId, TextEdit r, ISender sender, CancellationToken ct) =>
        (await sender.Send(new EditTextCommand(postId, r.Part, r.Key, r.Text, r.Expected, r.Culture), ct)).ToOkResult();
}

/// <summary>
/// POST /posts/{postId}/contents/{contentId}/lock: the studio takes or keeps the caller's lock of a content while they
/// edit it. Reading the post is enough here: Content decides who may lock the content.
/// </summary>
public sealed class LockContent : IEndpoint
{
    /// <summary><see cref="Refresh"/>: keep a lock the caller holds (never takes a lost one again), else take it.</summary>
    public sealed record ContentLockCall(bool Refresh = false);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPost("/posts/{postId:int}/contents/{contentId}/lock", HandleAsync)
            .RequirePermission(ContentDesignerPermissions.Read)
            .WithName("ContentDesigner_LockContent")
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithSummary("Take, or keep, the caller's lock of a content of the post while they edit it, through Content (409 while someone else holds it).");

    private static async Task<Results<Ok<ContentLockAnswer>, ProblemHttpResult>> HandleAsync(int postId, string contentId, ContentLockCall r,
        ISender sender, CancellationToken ct) =>
        (await sender.Send(new LockContentCommand(postId, contentId, r.Refresh), ct)).ToOkResult();
}

/// <summary>
/// PUT /posts/{postId}/contents/{contentId}/values: a content's values edited in the studio's Properties panel, saved
/// through Content as one revision (Content decides who may, and checks them against the field).
/// </summary>
public sealed class EditContentValues : IEndpoint
{
    /// <summary>The content's whole values object, the values the studio showed before (others in Content are a conflict), and the culture the workspace is answered in.</summary>
    public sealed record ContentValuesEdit(System.Text.Json.JsonElement Values, System.Text.Json.JsonElement? Before = null, string? Culture = null,
        System.Text.Json.JsonElement? Style = null);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPut("/posts/{postId:int}/contents/{contentId}/values", HandleAsync)
            .RequirePermission(ContentDesignerPermissions.Read)
            .WithName("ContentDesigner_EditContentValues")
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .WithSummary("Save the values of one content of the post through Content, as one revision (409 when they changed meanwhile). Returns the workspace.");

    private static async Task<Results<Ok<WorkspaceDto>, ProblemHttpResult>> HandleAsync(int postId, string contentId, ContentValuesEdit r,
        ISender sender, CancellationToken ct) =>
        (await sender.Send(new EditContentValuesCommand(postId, contentId, r.Values, r.Before, r.Culture, r.Style), ct)).ToOkResult();
}
