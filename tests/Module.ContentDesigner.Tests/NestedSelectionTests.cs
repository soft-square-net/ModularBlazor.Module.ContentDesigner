using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;
using RenderBlock = soft.square.net.ContentDesigner.Rendering.Model.RenderBlock;
using RenderDocument = soft.square.net.ContentDesigner.Rendering.Model.RenderDocument;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// Contents inside a post body (<c>post.news</c>: a heading and paragraphs in <c>block.body</c>): the canvas marks their
/// elements, so they are selected, formatted and edited in place; they get no place of their own in the design.
/// </summary>
public class NestedSelectionTests
{
    private const string Body = "c-body";
    private const string Heading = "c-heading";
    private const string Paragraph = "c-paragraph";
    private const string HeadingPart = "content:" + Heading;
    private const string ParagraphPart = "content:" + Paragraph;

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    /// <summary>The module's API with a heading and a rich text paragraph inside a body.</summary>
    private sealed class Api : HttpMessageHandler
    {
        public string Title { get; set; } = "A heading";
        public string Text { get; set; } = "<p>Hello big world</p>";
        public List<JsonElement> ValueEdits { get; } = [];
        public List<JsonElement> TextEdits { get; } = [];

        private object Workspace() => new
        {
            post = new { id = 7, publicId = "pub-7", title = "A post", kind = "post.news", kindVersion = 1, version = 1 },
            contents = new object[]
            {
                new { contentId = Body, nodeId = "body", fieldKey = "block.body", fieldVersion = 1, stage = "draft" },
                new { contentId = Heading, nodeId = "n-h", fieldKey = "block.heading", fieldVersion = 1, stage = "draft" },
                new { contentId = Paragraph, nodeId = "n-p", fieldKey = "block.paragraph", fieldVersion = 1, stage = "draft" }
            },
            document = new
            {
                kind = "post.news", title = "A post", culture = "en", direction = "ltr", root = new { headline = "A post" },
                contents = new[]
                {
                    new
                    {
                        id = Body, nodeId = "body", fieldKey = "block.body", fieldVersion = 1, content = new { }, style = new { },
                        children = new object[]
                        {
                            new { id = Heading, nodeId = "n-h", fieldKey = "block.heading", fieldVersion = 1, content = new { text = Title }, style = new { } },
                            new { id = Paragraph, nodeId = "n-p", fieldKey = "block.paragraph", fieldVersion = 1, content = new { text = Text }, style = new { } }
                        }
                    }
                }
            },
            kindValues = Array.Empty<object>(),
            fieldStyles = new { },
            blockFields = new Dictionary<string, object[]>
            {
                ["block.heading"] = [new { key = "text", label = "Text", kind = "Text" }],
                ["block.paragraph"] = [new { key = "text", label = "Text", kind = "RichText" }]
            },
            design = new
            {
                postId = 7, publicId = "pub-7", kind = "post.news", version = 1,
                draft = StudioJson.ToApi(new DViews(new DView([new DRegion("main", "Section")],
                    [new DPlacement("prop:headline", "main", 0), new DPlacement(DesignEditor.Body, "main", 1)]),
                    DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile)))
            },
            rights = new { postId = 7, canArrange = true, canPublish = true }
        };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/values", StringComparison.Ordinal))
            {
                ValueEdits.Add(JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement.Clone());
                Text = ValueEdits[^1].GetProperty("values").GetProperty("text").GetString()!;
                return Answer(Workspace());
            }
            if (path.EndsWith("/text", StringComparison.Ordinal))
            {
                TextEdits.Add(JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement.Clone());
                Title = TextEdits[^1].GetProperty("text").GetString()!;
                return Answer(Workspace());
            }
            if (path.EndsWith("/lock", StringComparison.Ordinal))
                return Answer(new { applies = true, @lock = new { holderId = "me", expiresAt = DateTimeOffset.UtcNow.AddMinutes(30), mine = true } });
            if (path.EndsWith("/workspace", StringComparison.Ordinal)) return Answer(Workspace());
            if (path.EndsWith("/rights", StringComparison.Ordinal)) return Answer(new { postId = 7, canArrange = true, canPublish = true });
            if (path.EndsWith("/events", StringComparison.Ordinal)) return Answer(new { events = Array.Empty<object>(), last = 0, more = false });
            return Answer(Array.Empty<object>());
        }

        private static HttpResponseMessage Answer(object value) =>
            new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value, StudioJson.Options), System.Text.Encoding.UTF8, "application/json") };
    }

    private sealed class NoDrafts : IDraftStore
    {
        public Task<bool> SaveAsync(string key, StoredDraft draft) => Task.FromResult(true);
        public Task<StoredDraft?> LoadAsync(string key) => Task.FromResult<StoredDraft?>(null);
        public Task RemoveAsync(string key) => Task.CompletedTask;
    }

    private static async Task<(StudioSession Session, Api Api, List<string> Toasts)> Opened()
    {
        var api = new Api();
        var toasts = new List<string>();
        var client = new ContentDesignerClient(new HttpClient(api) { BaseAddress = new Uri("http://localhost/") });
        var session = new StudioSession(7, () => client, e => e.Message, (text, _) => { toasts.Add(text); return ValueTask.CompletedTask; },
            new NoDrafts(), "editor-1");
        (await session.OpenAsync()).ShouldBeTrue(session.Error);
        return (session, api, toasts);
    }

    // ───────────── the canvas's marks ─────────────

    [Fact]
    public async Task The_nested_contents_are_marked_with_the_text_each_may_edit_in_place()
    {
        var (session, _, _) = await Opened();

        NestedBlocks.Of(session.Document!, session.CanEditText).Select(p => (p.Node, p.Id, p.Key)).ShouldBe(
            [("n-h", HeadingPart, "text"), ("n-p", ParagraphPart, null)]); // rich text is formatted, not typed over
        NestedBlocks.Of(session.Document!).ShouldAllBe(p => p.Key == null); // read only: selectable all the same
        NestedBlocks.IsNested(session.Document, ParagraphPart).ShouldBeTrue();
        NestedBlocks.IsNested(session.Document, "content:" + Body).ShouldBeFalse();
        NestedBlocks.TopPart(session.Document, ParagraphPart).ShouldBe("content:" + Body);
    }

    /// <summary>The marker as DynamicFields' renderer writes it: the contract module.js reads.</summary>
    [Fact]
    public async Task The_body_s_display_writes_each_nested_content_s_marker()
    {
        var (session, _, _) = await Opened();
        var text = new RenderProperty("text", "Text", PropertyKind.Text);
        var catalog = new RenderCatalog()
            .Add(new RenderField("block.body", 1, "Body", "CreativeWork", [], [new RenderChildRule("block.paragraph")]))
            .Add(new RenderField("block.heading", 1, "Heading", "CreativeWork", [text]))
            .Add(new RenderField("block.paragraph", 1, "Paragraph", "CreativeWork", [text with { Kind = PropertyKind.RichText }]))
            .Add("block.body", 1, "default", new ResolvedDisplay("default", 1, null, null,
                new DisplayTrees(new DisplayNode { Kind = "stack", Nodes = [new DisplayNode { Kind = "children" }] })));
        var page = RenderMapping.Page(session.Document!, RenderMapping.Design(session.Views!), Views.Mobile, session.CanEditText);
        soft.square.net.ContentDesigner.Rendering.BlockOverride show = (node, _) => builder =>
        {
            builder.OpenComponent<soft.square.net.Module.ContentDesigner.Panels.DisplayBlock>(0);
            builder.AddComponentParameter(1, "Node", node);
            builder.AddComponentParameter(2, "Catalog", catalog);
            builder.CloseComponent();
        };
        await using var renderer = new Microsoft.AspNetCore.Components.Web.HtmlRenderer(
            new ServiceCollection().BuildServiceProvider(), NullLoggerFactory.Instance);

        var html = await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<soft.square.net.ContentDesigner.Rendering.DesignBody>(
                Microsoft.AspNetCore.Components.ParameterView.FromDictionary(
                    new Dictionary<string, object?> { ["Page"] = page, ["Override"] = show }))).ToHtmlString());

        html.ShouldContain($"data-block-id=\"content:{Body}\"");
        html.ShouldContain($"{NestedBlocks.Marker}=\"n-h\"");
        html.ShouldContain($"{NestedBlocks.Marker}=\"n-p\"");
        html.ShouldNotContain($"{NestedBlocks.Marker}=\"body\""); // the top block has its selection id already
        html.ShouldContain("data-df-property=\"text\"");
    }

    [Fact]
    public void A_marked_style_keeps_what_it_said()
    {
        var marked = NestedBlocks.Marked(Json("""{ "size": "lg", "keyword-link": "plain" }"""), "n-1");

        marked.GetProperty("size").GetString().ShouldBe("lg");
        marked.GetProperty("keyword-link").GetProperty("base").GetString().ShouldBe("plain");
        marked.GetProperty("keyword-link").GetProperty("xl").GetString().ShouldBe("n-1");
        NestedBlocks.Marked(default, "n-1").GetProperty("keyword-link").GetProperty("xl").GetString().ShouldBe("n-1");
    }

    // ───────────── formatting and editing in place ─────────────

    [Fact]
    public async Task Words_of_a_nested_paragraph_are_formatted_and_saved_through_Content()
    {
        var (session, api, _) = await Opened();
        session.PickNode(ParagraphPart, null, null, null);
        session.SelectText(new TextSelection(ParagraphPart, "text", 6, 9, "big"));

        var (styled, words) = session.ToolbarShows(session.Target!);
        styled.ShouldBeFalse(); // no placement: no style tools
        words.ShouldNotBeNull();
        (await session.FormatTextAsync(TextFormat.Bold)).ShouldBeTrue(session.Error);

        var edit = api.ValueEdits.ShouldHaveSingleItem();
        edit.GetProperty("values").GetProperty("text").GetString().ShouldBe("<p>Hello <strong>big</strong> world</p>");
        edit.GetProperty("before").GetProperty("text").GetString().ShouldBe("<p>Hello big world</p>");
        session.SelectText(new TextSelection(ParagraphPart, "text", 6, 9, "big"));
        session.SelectionHas(TextFormat.Bold).ShouldBeTrue();
        session.Dirty.ShouldBeFalse();
    }

    [Fact]
    public async Task A_nested_heading_is_edited_in_place()
    {
        var (session, api, _) = await Opened();
        session.CanEditText(HeadingPart).ShouldBeTrue();
        ValueEditing.Activate(session, HeadingPart).ShouldBe(ActivateKind.Text);
        TextParts.With(session.Document!, HeadingPart, "text", "Shown at once").Contents[0].Children![0]
            .Content.GetProperty("text").GetString().ShouldBe("Shown at once");

        (await session.EditTextAsync(HeadingPart, "A new heading")).ShouldBeTrue(session.Error);

        var edit = api.TextEdits.ShouldHaveSingleItem();
        edit.GetProperty("part").GetString().ShouldBe(HeadingPart);
        edit.GetProperty("expected").GetString().ShouldBe("A heading");
        TextParts.TextOf(session.Document!, HeadingPart, "text").ShouldBe("A new heading");
    }

    // ───────────── the design: no place of its own ─────────────

    [Fact]
    public async Task A_nested_content_gets_no_placement_from_delete_or_drag()
    {
        var (session, _, toasts) = await Opened();
        session.Select(HeadingPart);

        session.Edit(v => DesignEditor.Delete(v, Views.Mobile, HeadingPart)).ShouldBeFalse();
        (await session.DropAsync(new CanvasDrop("new", null, Palette.Part(ParagraphPart), "region:main", "inside"))).ShouldBeFalse();

        toasts.Count.ShouldBe(2);
        session.Dirty.ShouldBeFalse();
        session.Selected.ShouldBe(HeadingPart);
    }

    [Fact]
    public async Task A_drop_next_to_a_nested_content_lands_next_to_what_holds_it()
    {
        var (session, _, _) = await Opened();

        (await session.DropAsync(new CanvasDrop("move", "prop:headline", null, ParagraphPart, "after"))).ShouldBeTrue();

        DesignEditor.Children(session.Current!, "main").ShouldBe([DesignEditor.Body, "prop:headline"]);
    }

    // ───────────── the body tree, problems and the SEO panel ─────────────

    [Fact]
    public async Task The_body_tree_selects_the_nested_content_itself()
    {
        var (session, _, _) = await Opened();

        var body = BodyTree.Of(session.Current!, session.Document!).ShouldHaveSingleItem();

        body.Select.ShouldBe("content:" + Body);
        body.Children.Select(c => c.Select).ShouldBe([HeadingPart, ParagraphPart]);
    }

    [Fact]
    public async Task A_problem_marks_the_nested_content_and_still_belongs_to_the_body()
    {
        var (session, _, _) = await Opened();
        var problem = new StudioProblem(null, new ContentRefusal(Paragraph, "n-p", null, "/content/text", "Too long"), "n-p", "Too long");

        ProblemTargets.Of(problem, session.Views, session.Document)!.Id.ShouldBe(ParagraphPart);
        ProblemTargets.Marks([problem], Views.Mobile, session.Views, session.Document).Keys.ShouldBe([ParagraphPart]);
        ProblemTargets.Marks([problem], Views.Amp, session.Views, session.Document).Keys.ShouldBe(["content:" + Body]);
        ProblemTargets.IsAbout(problem, "content:" + Body, session.Views, session.Document).ShouldBeTrue();
        ProblemTargets.IsAbout(problem, HeadingPart, session.Views, session.Document).ShouldBeFalse();
    }

    [Fact]
    public void A_node_that_is_no_content_belongs_to_the_content_around_it()
    {
        var empty = Json("{}");
        var plain = new RenderBlock("n-plain", "n-plain", "block.text", 1, empty, empty);
        var section = new RenderBlock("c-section", "n-section", "block.section", 1, empty, empty, [plain]);
        var body = new RenderBlock(Body, "body", "block.body", 1, empty, empty, [section]);
        var document = new RenderDocument("post.news", "en", "A post", empty, [body]);

        ProblemTargets.ContentOf(document, "n-plain")!.Id.ShouldBe("c-section");
        ProblemTargets.ContentOf(document, "body")!.Id.ShouldBe(Body);
        ProblemTargets.ContentOf(document, "nowhere").ShouldBeNull();
    }

    [Fact]
    public async Task The_SEO_panel_goes_to_a_nested_content()
    {
        var (session, _, _) = await Opened();
        foreach (var named in new[] { Paragraph, "n-p" })
        {
            var target = SeoTargets.Of(new SeoGoTo(7, named, "text", 1), session.Document, session.Current);
            target.ShouldBe(new SeoTarget(ParagraphPart, Paragraph, "text"));
        }
    }
}
