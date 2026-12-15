using System.Net;
using System.Text;
using Microsoft.Extensions.Localization;
using NSubstitute;
using soft.square.net.Module.ContentDesigner.WidgetsDesigner.Contracts;
using soft.square.net.Module.ContentDesigner.WidgetsDesigner.Panels;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Share.All.Localization;

namespace soft.square.net.Module.ContentDesigner.WidgetsDesigner.Tests;

/// <summary>What every component test registers: the package's texts through the platform's own localizer, a fake gateway and a studio registry.</summary>
public abstract class DesignerTestContext : BunitContext
{
    protected FakeGateway Gateway { get; } = new();
    protected StudioHandleRegistry Studios { get; } = new();
    protected FakeStudio Studio { get; } = new();

    protected DesignerTestContext()
    {
        Services.AddSingleton<IStringLocalizerFactory>(new EmbeddedJsonStringLocalizerFactory());
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(Gateway) { BaseAddress = new Uri("http://localhost/") });
        Services.AddSingleton(factory);
        Services.AddSingleton<IStudioHandles>(Studios);
        Studios.Register(Studio);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    protected static ContributionContext Post => new("widgets:widgets", WidgetsDesignerKeys.PostContext, "42");

    protected static void InCulture(string culture, Action test)
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo(culture);
            test();
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }
}

/// <summary>
/// The Widgets API (overrides, W3 contract section 3, and the settings read) and the Content Designer workspace read, answered from memory;
/// every call is recorded. <see cref="Fail"/> makes any call answer that status instead.
/// </summary>
public sealed class FakeGateway : HttpMessageHandler
{
    public const string PublicId = "post-public-42";

    public List<string> Calls { get; } = [];
    public List<string> Bodies { get; } = [];
    public HttpStatusCode? Fail { get; set; }
    public bool Throw { get; set; }
    public HttpStatusCode? FailOverrides { get; set; }
    public HttpStatusCode? FailSettings { get; set; }
    public HttpStatusCode? FailPut { get; set; }
    public string Overrides { get; set; } = $$"""{ "postPublicId": "{{PublicId}}", "version": 0, "hideAreas": [], "hideWidgets": [] }""";

    public const string Settings = """
        { "version": 3, "areas": {
            "post.sidebar": [ { "id": "latest-home", "type": "latest", "enabled": true, "title": { "ar": "آخر الأخبار", "en": "Latest" }, "options": {} } ],
            "post.after-body": [ { "id": "related-1", "type": "related", "enabled": true, "title": { "en": "Related" }, "options": {} } ],
            "home.sidebar": [ { "id": "home-latest", "type": "latest", "enabled": true, "title": { "en": "Home latest" }, "options": {} } ] } }
        """;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.PathAndQuery;
        Calls.Add($"{request.Method} {path}");
        if (request.Content is not null) Bodies.Add(await request.Content.ReadAsStringAsync(cancellationToken));
        if (Throw) throw new HttpRequestException("down");
        if (Fail is { } all) return Json(all, "{}");

        if (path == "/api/contentdesigner/studio/posts/42/workspace" || path.Contains("/workspace"))
            return Json(HttpStatusCode.OK, $$"""{ "post": { "publicId": "{{PublicId}}" } }""");
        if (path == "/api/widgets/settings") return FailSettings is { } s ? Json(s, "{}") : Json(HttpStatusCode.OK, Settings);
        if (path == $"/api/widgets/posts/{PublicId}/overrides")
        {
            if (request.Method == HttpMethod.Put)
            {
                if (FailPut is { } p) return Json(p, p == HttpStatusCode.BadRequest ? """{ "detail": "Unknown area." }""" : "{}");
                var sent = JsonDocument.Parse(Bodies[^1]).RootElement;
                var areas = sent.GetProperty("hideAreas").EnumerateArray().Select(a => a.GetString()!).ToArray();
                var widgets = sent.GetProperty("hideWidgets").EnumerateArray().Select(a => a.GetString()!).ToArray();
                var version = sent.GetProperty("version").GetInt32() + 1;
                Overrides = JsonSerializer.Serialize(new { postPublicId = PublicId, version, hideAreas = areas, hideWidgets = widgets });
                return Json(HttpStatusCode.OK, Overrides);
            }
            if (request.Method == HttpMethod.Delete)
            {
                Overrides = $$"""{ "postPublicId": "{{PublicId}}", "version": 0, "hideAreas": [], "hideWidgets": [] }""";
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            return FailOverrides is { } o ? Json(o, "{}") : Json(HttpStatusCode.OK, Overrides);
        }
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}

/// <summary>The studio session as the pane sees it: the platform's handle (it records the applied operations and can refuse) and the design view.</summary>
public sealed class FakeStudio : IStudioHandle, IStudioDesignView
{
    public List<StudioBlock> AreaBlocks { get; } = [];
    public HashSet<string> Held { get; } = [WidgetsDesignerKeys.PlacePermission];
    public List<(string View, IReadOnlyList<StudioLayoutOp> Ops, StudioLayoutOptions? Options)> Applied { get; } = [];
    public StudioLayoutResult? Refuse { get; set; }

    public string Studio => WidgetsDesignerKeys.Studio;
    public string ContextKey => WidgetsDesignerKeys.PostContext;
    public string ContextValue => "42";
    public string View { get; set; } = StudioViews.Mobile;
    public string Culture => "ar";
    public string? Selection => null;
    public long Revision => 7;
    public bool Linked { get; set; }
    public string? LinkedTo => Linked ? "mobile" : null;
    public IReadOnlyList<string> Regions { get; set; } = ["main", "aside"];
    public string? SelectedRegion { get; set; }
    public event Action? Changed;

    public bool HoldsPermission(string permission) => Held.Contains(permission);
    public IReadOnlyList<StudioBlock> Blocks(string template) => template == WidgetsDesignerKeys.Template ? AreaBlocks : [];
    public IReadOnlyList<StudioProblem> Problems(string? selection = null) => [];
    public bool Select(string? partId) => true;
    public Task CheckAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task<bool> ForkAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

    public Task<StudioLayoutResult> ApplyLayoutAsync(string view, IReadOnlyList<StudioLayoutOp> ops, StudioLayoutOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (Refuse is { } refusal) return Task.FromResult(refusal);
        Applied.Add((view, ops, options));
        return Task.FromResult(StudioLayoutResult.Done(Revision + 1));
    }

    public void Raise() => Changed?.Invoke();

    public static StudioBlock Block(string part, string region, int index, string area) =>
        new(part, region, index, JsonSerializer.SerializeToElement(new { area }), false);
}
