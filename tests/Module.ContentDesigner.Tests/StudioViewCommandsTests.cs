using System.Net;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// The view commands of the independent views plan (V1) in the studio: fork, link and re-sync are each one server call
/// that saves unsaved edits first, and one undo step. The session's methods; the studio's controls are in ViewsStudioTests (V4).
/// </summary>
public class StudioViewCommandsTests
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
                "/api/contentdesigner/posts/7/design" when request.Method == HttpMethod.Put => Json(Design(2, Sample())),
                "/api/contentdesigner/posts/7/design/views/tablet/fork" => Json(Design(2, Forked())),
                "/api/contentdesigner/posts/7/design/views/desktop/link" => Json(Design(2, Sample() with { Desktop = DView.Inherit(Views.Tablet) })),
                "/api/contentdesigner/posts/7/design/views/tablet/resync" when request.Method == HttpMethod.Get => Json("""
                    { "view": "tablet", "base": "mobile", "baseVersion": "0000000000000001", "currentVersion": "0000000000000002", "ancestorFound": true,
                      "changes": [ { "id": "placement:content:a/hidden", "change": { "op": "hidden", "target": "placement", "id": "content:a" }, "conflict": false } ],
                      "viewChanges": [], "upToDate": false }
                    """),
                "/api/contentdesigner/posts/7/design/views/tablet/resync" => Json(Design(3, Forked() with { Tablet = Forked().Tablet with { BaseVersion = "0000000000000002" } })),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            };
        }
    }

    private static string Design(int version, DViews views) =>
        $$"""{ "id": 1, "postId": 7, "publicId": "p", "kind": "post.news", "kindVersion": 2, "version": {{version}}, "draft": {{JsonSerializer.Serialize(StudioJson.ToApi(views), JsonSerializerOptions.Web)}} }""";

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
    };

    private static DViews Sample() => new(
        new DView([new DRegion("body", "Section")], [new DPlacement("content:a", "body", 0)], Mode: DView.Own),
        DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile));

    private static DViews Forked() => Sample() with
    {
        Tablet = new DView([new DRegion("body", "Section")], [new DPlacement("content:a", "body", 0)], Mode: DView.Own, Base: Views.Mobile, BaseVersion: "0000000000000001")
    };

    private static (StudioSession Session, Api Api) Open()
    {
        var api = new Api();
        var client = new ContentDesignerClient(new HttpClient(api) { BaseAddress = new Uri("http://localhost/") });
        var session = new StudioSession(7, () => client, e => e.Message, (_, _) => ValueTask.CompletedTask);
        session.TakeDesign(new PostDesignDto { PostId = 7, Version = 1, Draft = StudioJson.ToApi(Sample()) }, clearHistory: true);
        return (session, api);
    }

    [Fact]
    public async Task A_fork_saves_unsaved_edits_first_and_is_one_undo_step()
    {
        var (session, api) = Open();
        session.Edit(v => v with { Format = "full-visual" }).ShouldBeTrue();

        (await session.ForkViewAsync(Views.Tablet)).ShouldBeTrue(session.Error);

        api.Calls.Select(c => (c.Method, c.Path)).ShouldBe([
            ("PUT", "/api/contentdesigner/posts/7/design"),
            ("POST", "/api/contentdesigner/posts/7/design/views/tablet/fork")]);
        api.Calls[1].Body.ShouldBe("""{"version":2,"from":null}""");
        session.Views!.Tablet.Mode.ShouldBe(DView.Own);
        session.Views.Tablet.Base.ShouldBe(Views.Mobile);
        session.Dirty.ShouldBeFalse();

        session.Undo();
        session.Views!.Tablet.LinkedTo.ShouldBe(Views.Mobile);
    }

    [Fact]
    public async Task A_link_names_the_base_and_the_views_that_follow_come_along()
    {
        var (session, api) = Open();

        (await session.LinkViewAsync(Views.Desktop, Views.Tablet)).ShouldBeTrue(session.Error);

        api.Calls.Single().Body.ShouldBe("""{"version":1,"base":"Tablet"}""");
        session.Views!.Desktop.LinkedTo.ShouldBe(Views.Tablet);
        session.ReachOf(Views.Mobile).ShouldBe([Views.Mobile, Views.Tablet, Views.Desktop, Views.Amp], ignoreOrder: true);
        session.CanUndo.ShouldBeTrue();
    }

    [Fact]
    public async Task A_resync_compares_then_applies_the_changes_picked()
    {
        var (session, api) = Open();
        session.TakeDesign(new PostDesignDto { PostId = 7, Version = 2, Draft = StudioJson.ToApi(Forked()) }, clearHistory: true);

        var compare = await session.CompareWithBaseAsync(Views.Tablet);
        compare.ShouldNotBeNull(session.Error);
        compare.Changes.Single().Id.ShouldBe("placement:content:a/hidden");

        (await session.ResyncViewAsync(Views.Tablet, [compare.Changes.Single().Id])).ShouldBeTrue(session.Error);

        api.Calls.Last().Body.ShouldBe("""{"version":2,"changes":["placement:content:a/hidden"]}""");
        session.Views!.Tablet.BaseVersion.ShouldBe("0000000000000002");
        session.Undo();
        session.Views!.Tablet.BaseVersion.ShouldBe("0000000000000001");
        session.CanUndo.ShouldBeFalse();
    }
}
