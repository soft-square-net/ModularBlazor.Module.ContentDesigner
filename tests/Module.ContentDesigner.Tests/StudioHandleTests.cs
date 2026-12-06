using System.Globalization;
using System.Net;
using soft.square.net.Module.ContentDesigner.Studio.Handles;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// The studio contract (C1): what another module's panel reads of the open post's session, and the layout it may apply,
/// as one Undo step, refused with a reason (never thrown) when it may not.
/// </summary>
public class StudioHandleTests
{
    private sealed class Api : HttpMessageHandler
    {
        public string Rights { get; set; } = """{ "postId": 7, "canArrange": true, "canPublish": true }""";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            return Task.FromResult(path switch
            {
                "/api/contentdesigner/posts/7/rights" => Json(Rights),
                "/api/contentdesigner/posts/7/design/check" => Json("""
                    { "valid": false, "errors": 1, "warnings": 1, "problems": [
                        { "code": "required", "message": "The headline is required.", "severity": "Error", "path": "/mobile/placements/0", "view": "Mobile" },
                        { "code": "contrast", "message": "Low contrast.", "severity": "Warning", "path": "/mobile/placements/2", "view": "Mobile" }
                      ] }
                    """),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            });
        }
    }

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
    };

    /// <summary>A head (headline, author) over a body (an image); tablet, desktop and AMP show mobile's design.</summary>
    private static DViews Sample() => new(
        new DView(
            [new DRegion("head", "Section", Order: 0), new DRegion("main", "Section", Order: 1)],
            [new DPlacement("prop:headline", "head", 0), new DPlacement("prop:author", "head", 1), new DPlacement("content:a", "main", 0)]),
        DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile));

    private static (StudioSession Session, StudioHandle Handle, Api Api, List<string> Toasts) Open()
    {
        var api = new Api();
        var toasts = new List<string>();
        var client = new ContentDesignerClient(new HttpClient(api) { BaseAddress = new Uri("http://localhost/") });
        var session = new StudioSession(7, () => client, e => e.Message, (message, _) => { toasts.Add(message); return ValueTask.CompletedTask; });
        session.TakeDesign(new PostDesignDto { PostId = 7, Version = 1, Draft = StudioJson.ToApi(Sample()) }, clearHistory: true);
        return (session, session.Handle, api, toasts);
    }

    [Fact]
    public void It_names_the_open_post_and_what_the_studio_shows()
    {
        var (session, handle, _, _) = Open();

        handle.Studio.ShouldBe("contentdesigner");
        handle.ContextKey.ShouldBe("content.post");
        handle.ContextValue.ShouldBe("7");
        handle.View.ShouldBe(StudioViews.Mobile);
        handle.Selection.ShouldBeNull();

        session.SelectView(Views.Desktop);
        session.Select("prop:author");

        handle.View.ShouldBe(StudioViews.Desktop);
        handle.Selection.ShouldBe("prop:author");
    }

    [Fact]
    public void The_revision_grows_with_edits_undo_and_redo_and_changed_is_raised()
    {
        var (session, handle, _, _) = Open();
        var raised = 0;
        handle.Changed += () => raised++;
        var start = handle.Revision;

        session.Edit(v => DesignEditor.SetHidden(v, Views.Mobile, "prop:author", true)).ShouldBeTrue();
        handle.Revision.ShouldBe(start + 1);
        session.Undo();
        handle.Revision.ShouldBe(start + 2);
        session.Redo();
        handle.Revision.ShouldBe(start + 3);

        session.Select("prop:author"); // the selection changes, not the design
        handle.Revision.ShouldBe(start + 3);
        raised.ShouldBe(4);

        session.Notify(); // nothing the handle shows changed: no event
        raised.ShouldBe(4);
    }

    [Fact]
    public async Task A_layout_is_one_undo_step_and_is_announced()
    {
        var (session, handle, _, toasts) = Open();
        var before = session.Views;

        var result = await handle.ApplyLayoutAsync(StudioViews.Mobile,
        [
            StudioLayoutOp.Hide("prop:author"),
            StudioLayoutOp.Move("content:a", "region:head", 0),
            StudioLayoutOp.Span("content:a", 6),
            StudioLayoutOp.Token("content:a", "width", "wide")
        ], new StudioLayoutOptions { Label = "Apply AI layout", Source = "Module.Ai", BaseRevision = handle.Revision });

        result.Applied.ShouldBeTrue();
        result.Revision.ShouldBe(handle.Revision);
        var mobile = session.Views!.Mobile;
        DesignEditor.FindPlacement(mobile, "prop:author")!.Hidden.ShouldBeTrue();
        var image = DesignEditor.FindPlacement(mobile, "content:a")!;
        image.RegionId.ShouldBe("head");
        image.Span.ShouldBe("6");
        image.Tokens!["width"].ShouldBe("wide");
        DesignEditor.Children(mobile, "head")[0].ShouldBe("content:a");
        toasts.ShouldContain("Apply AI layout (by Module.Ai). Undo takes it back.");

        session.Undo(); // one step takes all four back
        session.Views.ShouldBeSameAs(before);
        session.CanUndo.ShouldBeFalse();
    }

    [Fact]
    public async Task One_operation_that_does_not_fit_refuses_them_all()
    {
        var (session, handle, _, _) = Open();
        var before = session.Views;

        var result = await handle.ApplyLayoutAsync(StudioViews.Mobile,
            [StudioLayoutOp.Hide("prop:author"), StudioLayoutOp.Move("prop:missing", "region:head")]);

        result.Applied.ShouldBeFalse();
        result.Code.ShouldBe(StudioLayoutRefusals.Invalid);
        result.Reason.ShouldNotBeNullOrWhiteSpace();
        session.Views.ShouldBeSameAs(before);
        session.CanUndo.ShouldBeFalse();
    }

    [Theory]
    [InlineData("token", "width", "12px")] // a raw value, not a pinned token
    [InlineData("span", null, null)]
    public async Task Values_that_are_not_the_themes_are_invalid(string kind, string? property, string? token)
    {
        var (_, handle, _, _) = Open();
        var op = kind == "token"
            ? StudioLayoutOp.Token("content:a", property!, token!)
            : new StudioLayoutOp(StudioLayoutOps.Span, "content:a", Value: JsonSerializer.SerializeToElement(13));

        (await handle.ApplyLayoutAsync(StudioViews.Mobile, [op])).Code.ShouldBe(StudioLayoutRefusals.Invalid);
    }

    [Fact]
    public async Task A_suggestion_made_on_an_older_design_is_stale()
    {
        var (session, handle, _, _) = Open();
        var seen = handle.Revision;
        session.Edit(v => DesignEditor.SetHidden(v, Views.Mobile, "prop:headline", true)).ShouldBeTrue();

        var result = await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.Hide("prop:author")],
            new StudioLayoutOptions { BaseRevision = seen });

        result.Code.ShouldBe(StudioLayoutRefusals.Stale);
        DesignEditor.FindPlacement(session.Views!.Mobile, "prop:author")!.Hidden.ShouldBeFalse();
    }

    [Fact]
    public async Task Inserts_and_unknown_views_are_unsupported()
    {
        var (_, handle, _, _) = Open();

        (await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.Insert("region:head", 0, JsonSerializer.SerializeToElement(new { template = "x" }))]))
            .Code.ShouldBe(StudioLayoutRefusals.Unsupported);
        (await handle.ApplyLayoutAsync("print", [StudioLayoutOp.Hide("prop:author")])).Code.ShouldBe(StudioLayoutRefusals.Unsupported);
    }

    [Fact]
    public async Task A_user_who_may_not_arrange_the_post_is_refused_with_a_reason()
    {
        var (session, handle, api, _) = Open();
        api.Rights = """{ "postId": 7, "canArrange": false, "canPublish": false, "reason": "no-right" }""";
        await session.VerifyRightsAsync();

        var result = await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.Hide("prop:author")]);

        result.Applied.ShouldBeFalse();
        result.Code.ShouldBe(StudioLayoutRefusals.Forbidden);
        result.Reason.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task A_view_that_inherits_gets_its_own_design_for_the_layout()
    {
        var (session, handle, _, _) = Open();

        (await handle.ApplyLayoutAsync(StudioViews.Desktop, [StudioLayoutOp.Hide("prop:author")])).Applied.ShouldBeTrue();

        session.Views!.Desktop.Inherits.ShouldBeFalse();
        DesignEditor.FindPlacement(session.Views.Desktop, "prop:author")!.Hidden.ShouldBeTrue();
        DesignEditor.FindPlacement(session.Views.Mobile, "prop:author")!.Hidden.ShouldBeFalse();
    }

    [Fact]
    public async Task Problems_and_warnings_are_kept_apart_and_found_by_part()
    {
        var (session, handle, _, _) = Open();
        (await session.CheckAsync()).ShouldBeTrue();

        var all = handle.Problems();
        all.Single(p => p.Code == "required").ShouldBe(new soft.square.net.ModularBlazor.Abstractions.Shell.StudioProblem("required", "The headline is required.", StudioProblemSeverity.Problem,
            "prop:headline", "/mobile/placements/0", "check"));
        all.Single(p => p.Code == "contrast").Severity.ShouldBe(StudioProblemSeverity.Warning);

        handle.Problems("prop:headline").ShouldHaveSingleItem().Code.ShouldBe("required");
        handle.Problems("region:main").ShouldHaveSingleItem().PartId.ShouldBe("content:a"); // inside the region
        handle.Problems("prop:author").ShouldBeEmpty();
    }

    [Fact]
    public async Task Contents_refusals_come_from_content()
    {
        var (session, handle, _, _) = Open();
        session.Refusals.Add("a", [new ContentRefusal("a", null, "publish", "/alt", "The image needs an alt text.")]);

        handle.Problems().ShouldContain(p => p.Source == "content" && p.Severity == StudioProblemSeverity.Problem);
    }

    [Fact]
    public void Select_says_whether_the_design_has_the_part()
    {
        var (session, handle, _, _) = Open();

        handle.Select("region:head").ShouldBeTrue();
        session.Selected.ShouldBe("region:head");
        handle.Select("prop:missing").ShouldBeFalse();
        session.Selected.ShouldBe("region:head");
        handle.Select(null).ShouldBeTrue();
        session.Selected.ShouldBeNull();
    }

    [Fact]
    public void The_registry_finds_the_open_post_until_it_closes()
    {
        var (_, handle, _, _) = Open();
        var handles = new soft.square.net.ModularBlazor.Abstractions.Shell.StudioHandleRegistry();

        using (handles.Register(handle))
            handles.Find("contentdesigner", "7").ShouldBeSameAs(handle);

        handles.Find("contentdesigner", "7").ShouldBeNull();
    }

    [Fact]
    public async Task Refusal_reasons_are_in_the_ui_language()
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo("ar");
            var (session, handle, _, _) = Open();
            var seen = handle.Revision;
            session.Edit(v => DesignEditor.SetHidden(v, Views.Mobile, "prop:headline", true)).ShouldBeTrue();

            (await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.Hide("prop:author")], new() { BaseRevision = seen }))
                .Reason.ShouldBe("تغيّر التصميم منذ اقتراح هذا: راجعه مرة أخرى.");
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }
}
