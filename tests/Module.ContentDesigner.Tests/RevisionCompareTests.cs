using System.Globalization;
using System.Net;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// The revision diff window's model (R3): it reads Content's revisions (R1) and the design's (R2), pairs their sides,
/// compares each on its own, gives Monaco the JSON of both sides, and restores the content, the design or both as new
/// revisions through each module's API.
/// </summary>
public class RevisionCompareTests
{
    private sealed class Api : HttpMessageHandler
    {
        public List<(string Method, string Path, string? Body)> Calls { get; } = [];
        public bool ContentForbidden { get; set; }
        public bool CanRestoreContent { get; set; } = true;
        public bool CanArrange { get; set; } = true;
        public bool ContentRestoreConflicts { get; set; }
        public bool HasDesign { get; set; } = true;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            Calls.Add((request.Method.Method, path, request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
            if (path.StartsWith("/api/content/", StringComparison.Ordinal) && ContentForbidden)
                return Problem(HttpStatusCode.Forbidden, "You may not see this post.");
            var route = path.Split('?')[0];
            return (request.Method.Method, route) switch
            {
                ("GET", "/api/content/posts/7/revisions") => Json($$"""
                    { "postId": 7, "version": 5, "revision": 3, "publishedRevision": 2, "hasLive": true, "canRestore": {{(CanRestoreContent ? "true" : "false")}},
                      "revisions": [
                        { "revision": 3, "kind": "working", "action": "edited", "by": "u1", "at": "2026-12-05T10:00:00Z", "state": "Draft", "title": "T3", "live": false, "latest": true },
                        { "revision": 2, "kind": "published", "action": "published", "by": "desk", "at": "2026-12-05T08:30:00Z", "state": "Published", "title": "T2", "live": true, "latest": false },
                        { "revision": 1, "kind": "working", "action": "created", "by": "u1", "at": "2026-12-05T07:00:00Z", "state": "Draft", "title": "T1", "live": false, "latest": false }
                      ] }
                    """),
                ("GET", "/api/content/posts/7/diff") => Json("""
                    { "subject": "post", "subjectId": "7",
                      "from": { "revision": 2, "label": "revision", "by": "desk", "at": "2026-12-05T08:30:00Z", "state": "Published", "schemaId": "post.news", "schemaVersion": 1 },
                      "to": { "revision": null, "label": "working", "by": null, "at": null, "state": "Draft", "schemaId": "post.news", "schemaVersion": 1 },
                      "identical": false, "summary": { "changed": 1, "added": 0, "removed": 0, "moved": 0, "styleChanged": 0 }, "fieldsKnown": true,
                      "nodes": [ { "nodeId": "$root", "change": "changed", "moved": false, "fieldKey": "post.news", "fieldVersion": 1, "fromFieldVersion": null,
                        "fieldTitle": "News", "title": "Floods", "parentId": null, "fromParentId": null, "depth": 0, "contentId": null,
                        "values": [ { "key": "headline", "label": "Headline", "kind": "Text", "change": "changed", "before": "north", "after": "south",
                          "texts": [ { "language": null, "formatOnly": false, "words": [ { "op": "delete", "text": "north" }, { "op": "insert", "text": "south" } ] } ],
                          "assets": null } ],
                        "style": [] } ] }
                    """),
                ("GET", "/api/content/posts/7/tree") => Json($$"""
                    { "side": { "revision": null, "label": "x", "schemaId": "post.news", "schemaVersion": 1 },
                      "root": { "nodeId": "$root", "content": { "headline": "{{Query(path, "side")}}" }, "children": [] } }
                    """),
                ("POST", "/api/content/posts/7/restore") => ContentRestoreConflicts
                    ? Problem(HttpStatusCode.Conflict, "The post changed meanwhile.")
                    : Json("""{ "id": 7, "version": 6 }"""),
                ("GET", "/api/contentdesigner/posts/7/design") => HasDesign ? Json(Design(4, published: true)) : new HttpResponseMessage(HttpStatusCode.NotFound),
                ("GET", "/api/contentdesigner/posts/7/design/revisions") => Json("""
                    { "items": [
                        { "number": 3, "kind": "saved", "kindVersion": 1, "designVersion": 4, "by": "u1", "at": "2026-12-05T09:30:00Z", "live": false, "current": true },
                        { "number": 2, "kind": "published", "kindVersion": 1, "designVersion": 3, "publishedVersion": 1, "by": "desk", "at": "2026-12-05T08:00:00Z", "live": true, "current": false },
                        { "number": 1, "kind": "created", "kindVersion": 1, "designVersion": 1, "by": "u1", "at": "2026-12-05T06:00:00Z", "live": false, "current": false }
                      ], "page": 1, "pageSize": 100, "total": 3 }
                    """),
                ("GET", "/api/contentdesigner/posts/7/rights") =>
                    Json($$"""{ "postId": 7, "canArrange": {{(CanArrange ? "true" : "false")}}, "canPublish": false }"""),
                ("GET", "/api/contentdesigner/posts/7/design/diff") => Json("""
                    { "subject": "design", "postId": 7,
                      "from": { "source": "revision", "revision": 2, "kind": "published", "designVersion": 3 },
                      "to": { "source": "draft", "designVersion": 4 },
                      "formatBefore": null, "formatAfter": null, "changed": true,
                      "views": [
                        { "view": "mobile", "inheritsFrom": null, "changed": false, "changes": [] },
                        { "view": "tablet", "inheritsFrom": "mobile", "changed": false, "changes": [] },
                        { "view": "desktop", "inheritsFrom": null, "changed": true, "changes": [ { "op": "hidden", "target": "placement", "id": "content:a" } ] },
                        { "view": "amp", "inheritsFrom": null, "changed": false, "changes": [] } ] }
                    """),
                ("GET", "/api/contentdesigner/posts/7/design/revisions/2") => Json($$"""
                    { "revision": { "number": 2, "kind": "published", "kindVersion": 1, "designVersion": 3, "by": "desk", "at": "2026-12-05T08:00:00Z", "live": true, "current": false },
                      "views": {{Views("rev2")}} }
                    """),
                ("POST", "/api/contentdesigner/posts/7/design/revisions/2/restore") => Json(Design(5, published: true)),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            };
        }

        private static string Query(string path, string name) =>
            path.Split('?') is [_, var query] ? query.Split('&').Select(p => p.Split('=')).FirstOrDefault(p => p[0] == name)?[1] ?? "" : "";
    }

    private static string Views(string region) =>
        $$"""{ "mobile": { "regions": [ { "id": "{{region}}", "kind": "Section" } ], "placements": [] } }""";

    private static string Design(int version, bool published) =>
        $$"""{ "id": 1, "postId": 7, "publicId": "p", "kind": "post.news", "kindVersion": 1, "version": {{version}}, "draft": {{Views("draft")}}{{(published ? $$""", "published": { "designVersion": 3, "kindVersion": 1, "views": {{Views("live")}} }""" : "")}} }""";

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
    };

    private static HttpResponseMessage Problem(HttpStatusCode status, string detail) => new(status)
    {
        Content = new StringContent($$"""{ "title": "Refused", "detail": "{{detail}}" }""", System.Text.Encoding.UTF8, "application/problem+json")
    };

    private static (RevisionCompare Model, Api Api) Open(Action<Api>? setUp = null, StudioSession? studio = null)
    {
        var api = new Api();
        setUp?.Invoke(api);
        var http = new HttpClient(api) { BaseAddress = new Uri("http://localhost/") };
        var model = new RevisionCompare(7, new ContentRevisions(http), () => new ContentDesignerClient(http), e => e.Message,
            id => id == 7 ? studio : null);
        return (model, api);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task By_default_the_published_content_and_design_are_compared_with_now_and_the_draft()
    {
        var (model, _) = Open();

        await model.LoadAsync(pairDesign: false, ct: Ct);

        model.ContentFrom.ShouldBe("published");
        model.ContentTo.ShouldBe("working");
        model.DesignFrom.ShouldBe("published");
        model.DesignTo.ShouldBe("draft");
        model.DesignVersion.ShouldBe(4);
        model.CanArrange.ShouldBeTrue();
    }

    [Fact]
    public async Task The_design_side_is_paired_with_the_time_of_the_content_side()
    {
        var (model, _) = Open();

        await model.LoadAsync(contentFrom: "2", ct: Ct);

        model.ContentFrom.ShouldBe("2");
        model.DesignFrom.ShouldBe("2"); // content revision 2 was written at 08:30; design revision 2 at 08:00 was the draft then
        model.DesignSideAt(DateTimeOffset.Parse("2026-12-05T06:30:00Z", CultureInfo.InvariantCulture)).ShouldBe("1");
        model.DesignSideAt(DateTimeOffset.Parse("2026-12-05T05:00:00Z", CultureInfo.InvariantCulture)).ShouldBeNull();
    }

    [Fact]
    public async Task Sides_given_by_the_caller_win()
    {
        var (model, _) = Open();

        await model.LoadAsync("1", "3", "1", "Published", ct: Ct);

        (model.ContentFrom, model.ContentTo, model.DesignFrom, model.DesignTo).ShouldBe(("1", "3", "1", "published"));
    }

    [Fact]
    public async Task Both_diffs_are_read_with_the_chosen_sides()
    {
        var (model, api) = Open();
        await model.LoadAsync("2", null, "2", null, ct: Ct);

        await model.CompareAsync(Ct);

        model.Content.ShouldNotBeNull();
        model.Content.Summary.Changed.ShouldBe(1);
        model.Content.Nodes.Single().Values.Single().Texts!.Single().Words.Select(w => w.Op).ShouldBe(["delete", "insert"]);
        model.Design.ShouldNotBeNull();
        model.Design.Views.Single(v => v.View == "desktop").Changes.Single().Op.ShouldBe("hidden");
        api.Calls.ShouldContain(c => c.Path == "/api/content/posts/7/diff?from=2&to=working");
        api.Calls.ShouldContain(c => c.Path == "/api/contentdesigner/posts/7/design/diff?from=2&to=draft");
    }

    [Fact]
    public async Task A_refused_content_leaves_the_design_diff()
    {
        var (model, _) = Open(a => a.ContentForbidden = true);
        await model.LoadAsync(ct: Ct);

        await model.CompareAsync(Ct);

        model.Content.ShouldBeNull();
        model.ContentError.ShouldNotBeNull();
        model.ContentError.ShouldContain("You may not see this post.");
        model.Design.ShouldNotBeNull();
        model.CanRestoreContent.ShouldBeFalse();
    }

    [Fact]
    public async Task A_post_without_a_design_compares_its_content_only()
    {
        var (model, _) = Open(a => a.HasDesign = false);
        await model.LoadAsync(ct: Ct);

        await model.CompareAsync(Ct);

        model.HasDesign.ShouldBeFalse();
        model.Design.ShouldBeNull();
        model.DesignError.ShouldBeNull();
        model.Content.ShouldNotBeNull();
    }

    [Fact]
    public async Task Raw_gives_the_json_of_both_sides_and_reads_each_side_once()
    {
        var (model, api) = Open();
        await model.LoadAsync("2", null, "2", null, ct: Ct);

        var (contentBefore, contentAfter) = await model.RawAsync(RawSubject.Content, Ct);
        var (designBefore, designAfter) = await model.RawAsync(RawSubject.Design, Ct);
        await model.RawAsync(RawSubject.Content, Ct);

        contentBefore.ShouldContain("\"headline\": \"2\"");
        contentAfter.ShouldContain("\"headline\": \"working\"");
        contentBefore.ShouldContain('\n'); // indented for Monaco
        designBefore.ShouldContain("rev2");
        designAfter.ShouldContain("draft");
        api.Calls.Count(c => c.Path.StartsWith("/api/content/posts/7/tree", StringComparison.Ordinal)).ShouldBe(2);
    }

    [Fact]
    public async Task The_published_design_side_is_the_live_views()
    {
        var (model, _) = Open();
        await model.LoadAsync(pairDesign: false, ct: Ct);

        var (before, _) = await model.RawAsync(RawSubject.Design, Ct);

        before.ShouldContain("live");
    }

    [Fact]
    public async Task Only_a_stored_older_side_with_a_difference_and_the_right_can_be_restored()
    {
        var (model, _) = Open();
        await model.LoadAsync(pairDesign: false, ct: Ct);
        await model.CompareAsync(Ct);
        model.CanRestoreContent.ShouldBeFalse(); // published is no stored revision number
        model.CanRestoreDesign.ShouldBeFalse();

        model.ContentFrom = "2";
        model.DesignFrom = "2";
        model.CanRestoreContent.ShouldBeTrue();
        model.CanRestoreDesign.ShouldBeTrue();

        model.DesignFrom = "3"; // the current revision: nothing to bring back
        model.CanRestoreDesign.ShouldBeFalse();

        var (denied, _) = Open(a => { a.CanRestoreContent = false; a.CanArrange = false; });
        await denied.LoadAsync("2", null, "2", null, ct: Ct);
        await denied.CompareAsync(Ct);
        denied.CanRestoreContent.ShouldBeFalse();
        denied.CanRestoreDesign.ShouldBeFalse();
    }

    [Fact]
    public async Task Restoring_both_sends_the_content_then_the_design_with_the_versions_read()
    {
        var (model, api) = Open();
        await model.LoadAsync("2", null, "2", null, ct: Ct);
        await model.CompareAsync(Ct);

        var outcome = await model.RestoreAsync(true, true, Ct);

        outcome.ShouldBe(new RestoreOutcome(true, true, null));
        var posts = api.Calls.Where(c => c.Method == "POST").ToList();
        posts.Select(c => c.Path).ShouldBe(["/api/content/posts/7/restore", "/api/contentdesigner/posts/7/design/revisions/2/restore"]);
        posts[0].Body.ShouldBe("""{"version":5,"revision":2}""");
        posts[1].Body.ShouldBe("""{"version":4}""");
        model.ContentRestored.ShouldBeTrue();
        model.DesignRestored.ShouldBeTrue();
        // the lists and diffs are read again after a restore
        api.Calls.Count(c => c.Path.StartsWith("/api/content/posts/7/diff", StringComparison.Ordinal)).ShouldBe(2);
    }

    [Fact]
    public async Task A_refused_content_restore_does_not_restore_the_design()
    {
        var (model, api) = Open(a => a.ContentRestoreConflicts = true);
        await model.LoadAsync("2", null, "2", null, ct: Ct);
        await model.CompareAsync(Ct);

        var outcome = await model.RestoreAsync(true, true, Ct);

        outcome.ContentRestored.ShouldBeFalse();
        outcome.DesignRestored.ShouldBeFalse();
        outcome.Error.ShouldNotBeNull();
        outcome.Error.ShouldContain("The post changed meanwhile.");
        api.Calls.ShouldNotContain(c => c.Path.Contains("/design/revisions/2/restore", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_design_restore_with_the_post_open_goes_through_the_studio_which_saves_first()
    {
        var api = new Api();
        var http = new HttpClient(api) { BaseAddress = new Uri("http://localhost/") };
        var client = new ContentDesignerClient(http);
        var studio = new StudioSession(7, () => client, e => e.Message, (_, _) => ValueTask.CompletedTask);
        studio.TakeDesign(new PostDesignDto
        {
            PostId = 7, Version = 4,
            Draft = StudioJson.ToApi(new DViews(new DView([new DRegion("body", "Section")], []),
                DView.Inherit(soft.square.net.Module.ContentDesigner.Studio.Views.Mobile),
                DView.Inherit(soft.square.net.Module.ContentDesigner.Studio.Views.Mobile),
                DView.Inherit(soft.square.net.Module.ContentDesigner.Studio.Views.Mobile)))
        }, clearHistory: true);
        var model = new RevisionCompare(7, new ContentRevisions(http), () => client, e => e.Message, _ => studio);
        await model.LoadAsync("2", null, "2", null, ct: Ct);
        await model.CompareAsync(Ct);

        var outcome = await model.RestoreAsync(false, true, Ct);

        outcome.ShouldBe(new RestoreOutcome(false, true, null));
        studio.Design!.Version.ShouldBe(5); // the studio took the restored draft
        api.Calls.ShouldNotContain(c => c.Path == "/api/content/posts/7/restore");
    }

    [Fact]
    public void Sides_read_as_words()
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo("en");
            RevisionCompare.SideName("working").ShouldBe("Now (working version)");
            RevisionCompare.SideName("draft").ShouldBe("The draft");
            RevisionCompare.SideName("4").ShouldBe("Revision 4");
            CultureInfo.CurrentUICulture = new CultureInfo("ar");
            RevisionCompare.SideName("4").ShouldBe("المراجعة 4");
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    [Fact]
    public void The_window_is_a_dialog_other_modules_open_by_id_and_prefers_a_window()
    {
        var attribute = typeof(soft.square.net.Module.ContentDesigner.Dialogs.RevisionDiffWindow)
            .GetCustomAttributes(typeof(soft.square.net.ModularBlazor.Abstractions.ClientDialogAttribute), false)
            .Cast<soft.square.net.ModularBlazor.Abstractions.ClientDialogAttribute>().Single();

        attribute.Id.ShouldBe("Module.ContentDesigner/revision-diff");
        attribute.Window.ShouldBeTrue();
    }
}
