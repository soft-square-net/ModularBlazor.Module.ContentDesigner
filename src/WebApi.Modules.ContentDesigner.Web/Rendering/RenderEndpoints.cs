using soft.square.net.WebApi.Modules.ContentDesigner.Core;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Rendering;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Web.Rendering;

/// <summary>
/// GET /render/{publicId}?culture=&amp;view= and GET /render/{publicId}/amp?culture=: a published post with its published
/// design, as a whole HTML page (a web page, or the AMP page). Anonymous, like Content's public API; the tenant comes
/// from the host name or the X-Tenant header. The public routes of the site (/amp/{publicId}/{slug}) come with the Site
/// module and call these.
/// <para>Independent views (V2): <c>view</c> is <c>mobile</c>, <c>tablet</c> or <c>desktop</c> (any other answers 400).
/// While the design's web views share one tree every view gets the one responsive page; otherwise each gets its own
/// page, and no <c>view</c> means Mobile, the base. Every answer carries <see cref="OutputsHeader"/>: the distinct web
/// pages, <c>responsive</c> or the views whose page differs, base first (<c>mobile,desktop</c>), so the site knows
/// whether to ask per device and to send <c>Vary</c>.</para>
/// <para><c>ads=none</c> (the only value) leaves the design's ad slots out: the page has no ad marker (the reader app asks so).
/// Without it the page carries its markers, which the site turns into ads or removes.</para>
/// </summary>
public sealed class RenderPage : IEndpoint
{
    /// <summary>The response header that lists the design's distinct web pages.</summary>
    public const string OutputsHeader = "X-Design-Outputs";

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/render/{publicId}", (string publicId, string? culture, string? view, string? ads, HttpContext http, ISender sender, CancellationToken ct) =>
                HandleAsync(publicId, culture, false, view, http, sender, ct, ads))
            .AllowAnonymous()
            .Produces<string>(StatusCodes.Status200OK, "text/html")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .WithName("ContentDesigner_RenderPage")
            .WithSummary("The published post as its designed HTML page for a web view (mobile, tablet or desktop).")
            .WithDescription("Without view: the responsive page, or the mobile page when the web views differ. The X-Design-Outputs "
                + "header lists the distinct web pages: 'responsive', or the views whose page differs, base first ('mobile,desktop'). "
                + "ads=none leaves the ad slots out of the page.");

    public static async Task<Results<ContentHttpResult, ProblemHttpResult>> HandleAsync(string publicId, string? culture, bool amp, string? view,
        HttpContext http, ISender sender, CancellationToken ct, string? ads = null)
    {
        if (ads is { Length: > 0 } && !string.Equals(ads, "none", StringComparison.OrdinalIgnoreCase))
            return TypedResults.Problem(Texts.T("Only «none» is a value of ads (it leaves the ad slots out of the page)."), statusCode: StatusCodes.Status400BadRequest);
        var result = await sender.Send(new RenderPublishedQuery(publicId, amp, culture, view, WithoutAds: ads is { Length: > 0 }), ct);
        if (!result.IsSuccess) return result.ToProblem();
        http.Response.Headers[OutputsHeader] = string.Join(',', result.Value.Outputs);
        return TypedResults.Text(result.Value.Html, "text/html; charset=utf-8");
    }
}

public sealed class RenderAmpPage : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/render/{publicId}/amp", (string publicId, string? culture, HttpContext http, ISender sender, CancellationToken ct) =>
                RenderPage.HandleAsync(publicId, culture, true, null, http, sender, ct))
            .AllowAnonymous()
            .Produces<string>(StatusCodes.Status200OK, "text/html")
            .WithName("ContentDesigner_RenderAmpPage")
            .WithSummary("The published post as its designed AMP page.");
}
