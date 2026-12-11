using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Formats;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Web.Formats;

/// <summary>
/// GET /posts/{postId}/formats?device=mobile|tablet|desktop: the formats of the post's kind (the starter formats and the
/// tenant's own <c>full-…</c> displays), best first, with their scores and reasons (the Personalized Formatter). A
/// design takes one by saving its draft with <c>format</c> set.
/// </summary>
public sealed class Suggest : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/posts/{postId:int}/formats", HandleAsync)
            .RequirePermission(ContentDesignerPermissions.Source, ContentDesignerPermissions.Read)
            .WithName("ContentDesigner_SuggestFormats")
            .WithSummary("The formats a post can be shown in, ranked for a device, with the reasons.");

    private static async Task<Results<Ok<FormatSuggestions>, ProblemHttpResult>> HandleAsync(int postId, ISender sender, CancellationToken ct,
        string? device = null) =>
        (await sender.Send(new SuggestFormatsQuery(postId, device), ct)).ToOkResult();
}
