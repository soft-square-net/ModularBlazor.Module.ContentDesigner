using System.Net;
using System.Text.Json;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// The studio offers the AMP view only while the tenant uses AMP (Module.Seo's site settings); without Module.Seo, or when
/// it can't be reached, the view stays offered. The AMP view as stored is never changed by the setting.
/// </summary>
public class AmpViewTests
{
    /// <summary>Answers Module.Seo's site settings (or fails) and the module's check, remembering what was sent.</summary>
    private sealed class Api(Func<HttpRequestMessage, HttpResponseMessage> seo) : HttpMessageHandler
    {
        public List<HttpRequestMessage> SeoCalls { get; } = [];
        public List<string> CheckBodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/api/seo/site/settings.json", StringComparison.Ordinal))
            {
                SeoCalls.Add(request);
                return seo(request);
            }
            CheckBodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            return Json("""{ "valid": true, "errors": 0, "warnings": 0, "problems": [] }""");
        }
    }

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
    };

    private static HttpResponseMessage Settings(bool amp) =>
        Json($$"""{ "version": 3, "indexable": true, "amp": {{(amp ? "true" : "false")}}, "hosts": {}, "languages": ["en"], "thinTagThreshold": 3, "llmsTxt": false }""");

    private static DViews Design() => new(
        new DView([new DRegion("body", "Section")], [new DPlacement("content:a", "body", 0)]),
        DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile),
        // An AMP view of its own, with an override: it must stay as it is while AMP is off.
        new DView([new DRegion("amp-body", "Section")], [new DPlacement("content:a", "amp-body", 0) { Hidden = true }]));

    private static (StudioSession Session, Api Api, HttpClient Http) Open(Func<HttpRequestMessage, HttpResponseMessage> seo)
    {
        var api = new Api(seo);
        var http = new HttpClient(api) { BaseAddress = new Uri("http://localhost/") };
        var client = new WebApi.Modules.ContentDesigner.Client.ContentDesignerClient(http);
        var session = new StudioSession(7, () => client, e => e.Message, (_, _) => ValueTask.CompletedTask);
        session.TakeDesign(new WebApi.Modules.ContentDesigner.Client.PostDesignDto { PostId = 7, Version = 1, Draft = StudioJson.ToApi(Design()) }, clearHistory: true);
        return (session, api, http);
    }

    private static bool ChecksOnlyWebViews(string body)
    {
        using var json = JsonDocument.Parse(body);
        return json.RootElement.TryGetProperty("views", out var views) && views.ValueKind == JsonValueKind.Array
               && views.EnumerateArray().Select(v => v.GetString()).SequenceEqual(["Mobile", "Tablet", "Desktop"]);
    }

    private static bool ChecksAllViews(string body)
    {
        using var json = JsonDocument.Parse(body);
        return !json.RootElement.TryGetProperty("views", out var views) || views.ValueKind == JsonValueKind.Null;
    }

    [Fact]
    public async Task With_amp_on_the_amp_view_is_offered()
    {
        var (session, api, http) = Open(_ => Settings(amp: true));

        await session.ReadAmpAsync(new HttpTenantAmp(http, "acme"));

        api.SeoCalls.ShouldHaveSingleItem().Headers.GetValues("X-Tenant").ShouldBe(["acme"]);
        session.AmpOffered.ShouldBeTrue();
        session.OfferedViews.ShouldBe(Views.All);
        session.SelectView(Views.Amp);
        session.View.ShouldBe(Views.Amp);
        (await session.CheckAsync()).ShouldBeTrue();
        ChecksAllViews(api.CheckBodies.Single()).ShouldBeTrue();
    }

    [Fact]
    public async Task With_amp_off_the_amp_view_is_not_offered_and_its_design_is_kept()
    {
        var (session, api, http) = Open(_ => Settings(amp: false));
        session.SelectView(Views.Amp); // open on AMP before the setting arrives
        var amp = session.Views![Views.Amp];

        await session.ReadAmpAsync(new HttpTenantAmp(http));

        session.AmpOffered.ShouldBeFalse();
        session.OfferedViews.ShouldBe([Views.Mobile, Views.Tablet, Views.Desktop]);
        session.View.ShouldBe(Views.Mobile); // moved off the view that went away
        session.SelectView(Views.Amp);
        session.View.ShouldBe(Views.Mobile);
        (await session.PreviewAsync(amp: true)).ShouldBeNull(); // no AMP page asked for
        (await session.CheckAsync()).ShouldBeTrue();
        ChecksOnlyWebViews(api.CheckBodies.Single()).ShouldBeTrue();

        // The stored AMP view, its override included, is untouched and still saved with the design.
        session.Views[Views.Amp].ShouldBeSameAs(amp);
        DesignEditor.FindPlacement(session.Views[Views.Amp], "content:a")!.Hidden.ShouldBeTrue();
        session.Dirty.ShouldBeFalse();
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]           // Module.Seo is not installed: the gateway has no route
    [InlineData(HttpStatusCode.ServiceUnavailable)] // installed but down
    [InlineData(HttpStatusCode.Forbidden)]          // not on for the tenant
    public async Task Without_an_answer_from_module_seo_the_amp_view_stays(HttpStatusCode status)
    {
        var (session, _, http) = Open(_ => new HttpResponseMessage(status));

        await session.ReadAmpAsync(new HttpTenantAmp(http));

        session.AmpOffered.ShouldBeTrue();
        session.OfferedViews.ShouldBe(Views.All);
    }

    [Fact]
    public async Task An_unreachable_or_odd_module_seo_keeps_the_amp_view()
    {
        var (unreachable, _, http) = Open(_ => throw new HttpRequestException("No route to host."));
        await unreachable.ReadAmpAsync(new HttpTenantAmp(http));
        unreachable.AmpOffered.ShouldBeTrue();

        var (odd, _, oddHttp) = Open(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>sign in</html>") });
        await odd.ReadAmpAsync(new HttpTenantAmp(oddHttp));
        odd.AmpOffered.ShouldBeTrue();

        var (noSetting, _, noSettingHttp) = Open(_ => Json("""{ "version": 1 }"""));
        await noSetting.ReadAmpAsync(new HttpTenantAmp(noSettingHttp));
        noSetting.AmpOffered.ShouldBeTrue();
    }

    [Fact]
    public async Task Without_an_http_client_the_amp_view_stays()
    {
        var (session, _, _) = Open(_ => Settings(amp: false));
        await session.ReadAmpAsync(null);
        session.AmpOffered.ShouldBeTrue();
    }
}
