using System.Globalization;
using System.Net;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>The studio's History panel (R2): the revisions, their changes in words, and a restore that saves first.</summary>
public class HistoryStudioTests
{
    private sealed class Api : HttpMessageHandler
    {
        public List<(string Method, string Path, string? Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            Calls.Add((request.Method.Method, path, request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
            return path switch
            {
                _ when path.StartsWith("/api/contentdesigner/posts/7/design/revisions?", StringComparison.Ordinal) => Json("""
                    { "items": [
                        { "number": 3, "kind": "restored", "kindVersion": 2, "designVersion": 3, "restoredFrom": 1, "by": "u1", "at": "2026-12-05T09:00:00Z", "live": false, "current": true },
                        { "number": 2, "kind": "published", "kindVersion": 2, "designVersion": 2, "publishedVersion": 1, "by": "desk", "at": "2026-12-05T08:00:00Z", "live": true, "current": false }
                      ], "page": 1, "pageSize": 50, "total": 2 }
                    """),
                "/api/contentdesigner/posts/7/design" when request.Method == HttpMethod.Put => Json(Design(2)),
                "/api/contentdesigner/posts/7/design/revisions/1/restore" => Json(Design(3)),
                "/api/contentdesigner/posts/7/rights" => Json("""{ "postId": 7, "canArrange": false, "canPublish": false, "reason": "no-right" }"""),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            };
        }
    }

    private static string Design(int version) =>
        $$"""{ "id": 1, "postId": 7, "publicId": "p", "kind": "post.news", "kindVersion": 2, "version": {{version}}, "draft": {{JsonSerializer.Serialize(StudioJson.ToApi(Sample()), JsonSerializerOptions.Web)}} }""";

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
    };

    private static DViews Sample() => new(
        new DView([new DRegion("body", "Section")], [new DPlacement("content:a", "body", 0)]),
        DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile));

    private static (StudioSession Session, Api Api) Open()
    {
        var api = new Api();
        var client = new ContentDesignerClient(new HttpClient(api) { BaseAddress = new Uri("http://localhost/") });
        var session = new StudioSession(7, () => client, e => e.Message, (_, _) => ValueTask.CompletedTask);
        session.TakeDesign(new PostDesignDto { PostId = 7, Version = 1, Draft = StudioJson.ToApi(Sample()) }, clearHistory: true);
        return (session, api);
    }

    [Fact]
    public async Task The_history_is_read_for_the_design_version_it_was_read_at()
    {
        var (session, _) = Open();
        session.HistoryStale.ShouldBeTrue();

        (await session.LoadHistoryAsync()).ShouldBeTrue();

        session.Revisions.Select(r => r.Number).ShouldBe([3, 2]);
        session.RevisionTotal.ShouldBe(2);
        session.HistoryStale.ShouldBeFalse();
    }

    [Fact]
    public async Task A_restore_saves_unsaved_edits_first_then_takes_the_restored_draft_with_undo()
    {
        var (session, api) = Open();
        session.Edit(v => v with { Format = "full-visual" }).ShouldBeTrue();

        (await session.RestoreRevisionAsync(1)).ShouldBeTrue();

        api.Calls.Select(c => (c.Method, c.Path.Split('?')[0])).ShouldBe([
            ("PUT", "/api/contentdesigner/posts/7/design"),
            ("POST", "/api/contentdesigner/posts/7/design/revisions/1/restore"),
            ("GET", "/api/contentdesigner/posts/7/design/revisions")]);
        api.Calls[1].Body.ShouldBe("""{"version":2}""");
        session.Design!.Version.ShouldBe(3);
        session.Dirty.ShouldBeFalse();
        session.CanUndo.ShouldBeTrue(); // back to the draft before the restore
        session.HistoryStale.ShouldBeFalse();
    }

    [Fact]
    public async Task A_read_only_studio_does_not_restore()
    {
        var (session, api) = Open();
        await session.VerifyRightsAsync();
        session.Locked.ShouldBeTrue();

        (await session.RestoreRevisionAsync(1)).ShouldBeFalse();
        api.Calls.ShouldNotContain(c => c.Path.Contains("/restore", StringComparison.Ordinal));
    }

    [Fact]
    public void Changes_read_as_sentences_in_the_ui_language()
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo("en");
            HistoryText.Describe(null, new DesignChange
            {
                Op = "moved", Target = "placement", Id = "prop:author",
                From = new DesignPosition { Parent = "head", Index = 3 }, To = new DesignPosition { Parent = "body", Index = 0 }
            }).ShouldBe("prop:author moved (from head, place 4 to body, place 1)");
            HistoryText.Describe(null, new DesignChange { Op = "changed", Target = "region", Id = "body", Property = "span", Before = null, After = "6" })
                .ShouldBe("Region body: span auto → 6");
            HistoryText.Describe(null, new DesignChange
            {
                Op = "changed", Target = "placement", Id = "content:a", Property = "tokens",
                Tokens = [new TokenChange { Token = "width", Before = "content", After = "wide" }]
            }).ShouldBe("content:a: style width: content → wide");
            HistoryText.Describe(null, new DesignChange { Op = "changed", Target = "view", Id = "tablet", Property = "inherits", Before = "mobile" })
                .ShouldBe("The view: inherits Mobile → its own design");
            HistoryText.View("amp").ShouldBe("AMP");

            CultureInfo.CurrentUICulture = new CultureInfo("ar");
            HistoryText.Describe(null, new DesignChange { Op = "hidden", Target = "placement", Id = "prop:author" }).ShouldBe("أُخفي prop:author");
            HistoryText.Kind("published").ShouldBe("منشور");
            HistoryText.View("mobile").ShouldBe("الجوال");
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }
}
