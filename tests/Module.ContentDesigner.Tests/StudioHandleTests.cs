using System.Text.Json;
using soft.square.net.ContentDesigner.Rendering.Model;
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
    public async Task Unknown_views_and_operations_are_unsupported()
    {
        var (_, handle, _, _) = Open();

        (await handle.ApplyLayoutAsync("print", [StudioLayoutOp.Hide("prop:author")])).Code.ShouldBe(StudioLayoutRefusals.Unsupported);
        (await handle.ApplyLayoutAsync(StudioViews.Mobile, [new StudioLayoutOp("rotate", "prop:author")])).Code.ShouldBe(StudioLayoutRefusals.Unsupported);
    }

    private static JsonElement Related(int count = 2) => JsonSerializer.SerializeToElement(new
    {
        template = "related-links",
        data = new
        {
            items = Enumerable.Range(1, count).Select(n => new
            {
                publicId = $"p{n}", postId = n, culture = "en", title = $"Related post {n}", permalink = $"/news/related-{n}"
            })
        }
    });

    [Fact]
    public async Task An_inserted_block_is_one_undo_step_and_redo_brings_it_back()
    {
        var (session, handle, _, toasts) = Open();
        var before = session.Views;

        var result = await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.Insert("region:main", null, Related())],
            new StudioLayoutOptions { Label = "Add related posts", Source = "Module.Search", BaseRevision = handle.Revision });

        result.Applied.ShouldBeTrue();
        result.Revision.ShouldBe(handle.Revision);
        var mobile = session.Views!.Mobile;
        var block = mobile.AllPlacements.Single(p => DesignEditor.IsBlock(p.Part));
        block.Part.ShouldBe("block:related-links-1");
        block.RegionId.ShouldBe("main");
        block.Block!.Template.ShouldBe("related-links");
        DesignEditor.Children(mobile, "main").ShouldBe(["content:a", "block:related-links-1"]); // the end of the container
        BlockCatalog.Links(block.Block.Data).Select(l => l.Title).ShouldBe(["Related post 1", "Related post 2"]);
        toasts.ShouldContain("Add related posts (by Module.Search). Undo takes it back.");
        handle.Select("block:related-links-1").ShouldBeTrue();

        var inserted = session.Views;
        session.Undo(); // one step takes the whole block back
        session.Views.ShouldBeSameAs(before);
        session.CanUndo.ShouldBeFalse();
        session.Redo();
        session.Views.ShouldBeSameAs(inserted);
    }

    [Fact]
    public async Task A_block_goes_in_at_the_index_asked_for_and_reaches_the_views_linked_to_that_view_only()
    {
        var (session, handle, _, _) = Open();
        session.Edit(v => DesignEditor.Detach(v, Views.Desktop)).ShouldBeTrue(); // desktop has a design of its own now

        (await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.Insert("region:head", 1, Related(1))])).Applied.ShouldBeTrue();

        DesignEditor.Children(session.Views!.Mobile, "head").ShouldBe(["prop:headline", "block:related-links-1", "prop:author"]);
        // Desktop has its own copy: an edit reaches the view and the views Linked to it, and nothing else.
        DesignEditor.Children(session.Views.Desktop, "head").ShouldNotContain("block:related-links-1");
        session.Views.Amp.Inherits.ShouldBeTrue(); // AMP follows mobile's design and shows the block through it
        DesignEditor.Children(DesignEditor.Resolve(session.Views, Views.Amp), "head").ShouldContain("block:related-links-1");
    }

    [Fact]
    public async Task A_second_block_gets_its_own_id_and_the_block_can_be_removed_again()
    {
        var (session, handle, _, _) = Open();
        (await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.Insert("main", null, Related(1))])).Applied.ShouldBeTrue(); // "main" without "region:"
        (await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.Insert("region:main", 0, Related(1))])).Applied.ShouldBeTrue();

        DesignEditor.Children(session.Views!.Mobile, "main").ShouldBe(["block:related-links-2", "content:a", "block:related-links-1"]);

        (await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.Remove("block:related-links-2")])).Applied.ShouldBeTrue();
        DesignEditor.FindPlacement(session.Views.Mobile, "block:related-links-2").ShouldBeNull();
    }

    [Fact]
    public async Task The_canvas_draws_an_inserted_block_and_a_click_selects_it()
    {
        var (session, handle, _, _) = Open();
        (await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.Insert("region:main", null, Related())])).Applied.ShouldBeTrue();

        var document = new soft.square.net.ContentDesigner.Rendering.Model.RenderDocument("post.news", "en", "Post", JsonSerializer.SerializeToElement(new { }), [], "ltr");
        var page = RenderMapping.Page(document, RenderMapping.Design(session.Views!), Views.Mobile);

        var node = page.Children.OfType<soft.square.net.ContentDesigner.Rendering.RegionNode>().Single(r => r.Id == "main").Children
            .OfType<soft.square.net.ContentDesigner.Rendering.TemplateNode>().Single();
        node.Attributes["data-block-id"].ShouldBe("block:related-links-1");
        node.Attributes["data-block-type"].ShouldBe("related-links");
        node.Attributes["data-block-label"].ToString().ShouldBe("Related links");
        StudioText.Title(session, "block:related-links-1").ShouldBe("Related links");
    }

    [Fact]
    public async Task An_insert_that_is_stale_is_refused_and_changes_nothing()
    {
        var (session, handle, _, _) = Open();
        var seen = handle.Revision;
        session.Edit(v => DesignEditor.SetHidden(v, Views.Mobile, "prop:headline", true)).ShouldBeTrue();
        var before = session.Views;

        var result = await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.Insert("region:main", null, Related())],
            new StudioLayoutOptions { BaseRevision = seen });

        result.Code.ShouldBe(StudioLayoutRefusals.Stale);
        result.Reason.ShouldNotBeNullOrWhiteSpace();
        session.Views.ShouldBeSameAs(before);
    }

    [Fact]
    public async Task A_user_who_may_not_arrange_the_post_cannot_insert()
    {
        var (session, handle, api, _) = Open();
        api.Rights = """{ "postId": 7, "canArrange": false, "canPublish": false, "reason": "no-right" }""";
        await session.VerifyRightsAsync();
        var before = session.Views;

        var result = await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.Insert("region:main", null, Related())]);

        result.Applied.ShouldBeFalse();
        result.Code.ShouldBe(StudioLayoutRefusals.Forbidden);
        result.Reason.ShouldNotBeNullOrWhiteSpace();
        session.Views.ShouldBeSameAs(before);
    }

    [Theory]
    [InlineData("unknown-template")]
    [InlineData("missing-region")]
    [InlineData("negative-index")]
    [InlineData("no-data")]
    [InlineData("no-items")]
    [InlineData("too-many-links")]
    [InlineData("script-address")]
    [InlineData("protocol-relative-address")]
    [InlineData("link-without-title")]
    public async Task A_part_that_does_not_fit_the_design_is_refused_with_a_reason_and_nothing_is_changed(string problem)
    {
        var (session, handle, _, _) = Open();
        var before = session.Views;
        var parent = "region:main";
        int? index = null;
        var part = Related();
        switch (problem)
        {
            case "unknown-template": part = JsonSerializer.SerializeToElement(new { template = "fancy-ad", data = new { } }); break;
            case "missing-region": parent = "region:nope"; break;
            case "negative-index": index = -1; break;
            case "no-data": part = JsonSerializer.SerializeToElement(new { template = "related-links" }); break;
            case "no-items": part = JsonSerializer.SerializeToElement(new { template = "related-links", data = new { items = Array.Empty<object>() } }); break;
            case "too-many-links": part = Related(BlockCatalog.MaxLinks + 1); break;
            case "script-address":
                part = JsonSerializer.SerializeToElement(new { template = "related-links", data = new { items = new[] { new { title = "x", permalink = "javascript:alert(1)" } } } });
                break;
            case "protocol-relative-address":
                part = JsonSerializer.SerializeToElement(new { template = "related-links", data = new { items = new[] { new { title = "x", permalink = "//evil.example/x" } } } });
                break;
            case "link-without-title":
                part = JsonSerializer.SerializeToElement(new { template = "related-links", data = new { items = new[] { new { permalink = "/a" } } } });
                break;
        }

        var result = await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.Insert(parent, index, part)]);

        result.Applied.ShouldBeFalse();
        result.Code.ShouldBe(StudioLayoutRefusals.Invalid);
        result.Reason.ShouldNotBeNullOrWhiteSpace();
        session.Views.ShouldBeSameAs(before);
        session.CanUndo.ShouldBeFalse();
    }

    [Fact]
    public async Task An_insert_among_other_operations_is_all_or_nothing()
    {
        var (session, handle, _, _) = Open();
        var before = session.Views;

        var result = await handle.ApplyLayoutAsync(StudioViews.Mobile,
            [StudioLayoutOp.Insert("region:main", null, Related()), StudioLayoutOp.Hide("prop:missing")]);

        result.Code.ShouldBe(StudioLayoutRefusals.Invalid);
        session.Views.ShouldBeSameAs(before);
    }

    [Fact]
    public async Task What_is_kept_is_the_checked_data_not_the_raw_value()
    {
        var (session, handle, _, _) = Open();
        var part = JsonSerializer.SerializeToElement(new
        {
            template = "related-links",
            data = new { onclick = "alert(1)", items = new[] { new { title = " A post ", permalink = "https://example.org/a", style = "color:red", postId = 4 } } }
        });

        (await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.Insert("region:main", null, part)])).Applied.ShouldBeTrue();

        var data = session.Views!.Mobile.AllPlacements.Single(p => p.Part == "block:related-links-1").Block!.Data;
        data.GetRawText().ShouldBe("""{"items":[{"title":"A post","permalink":"https://example.org/a","postId":"4"}]}""");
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
