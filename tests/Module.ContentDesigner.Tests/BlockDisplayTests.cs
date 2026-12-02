using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Model;
using RenderBlock = soft.square.net.ContentDesigner.Rendering.Model.RenderBlock;
using RenderDocument = soft.square.net.ContentDesigner.Rendering.Model.RenderDocument;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// The canvas's resolution (Displays D2): the placement's display → a block template not migrated yet → the field's
/// default display → a custom renderer → the starter layout.
/// </summary>
public class BlockDisplayTests
{
    private static readonly JsonElement Empty = JsonDocument.Parse("{}").RootElement;

    // ───────────── the choice ─────────────

    [Theory]
    [InlineData(false, false, false, BlockRendering.Renderer)]
    [InlineData(false, false, true, BlockRendering.Display)]
    [InlineData(false, true, false, BlockRendering.Template)]
    [InlineData(false, true, true, BlockRendering.Template)] // a template the migration has not taken yet still shapes it
    [InlineData(true, false, true, BlockRendering.Renderer)] // the AMP view keeps ContentDesigner's AMP renderers
    [InlineData(true, true, true, BlockRendering.Template)]
    public void Without_a_placement_display_template_then_default_display_then_renderer(bool amp, bool hasTemplate, bool hasDefault, BlockRendering expected) =>
        BlockDisplayChoice.Choose(amp, null, false, hasTemplate, hasDefault).Rendering.ShouldBe(expected);

    [Fact]
    public void The_placement_s_display_comes_first_when_the_field_has_it()
    {
        BlockDisplayChoice.Choose(false, "card", true, hasTemplate: true, hasDefaultDisplay: true).ShouldBe(new BlockChoice(BlockRendering.Display, "card"));
        // A display the field does not have (yet): the next step, as if the placement named none.
        BlockDisplayChoice.Choose(false, "card", false, hasTemplate: false, hasDefaultDisplay: true).ShouldBe(new BlockChoice(BlockRendering.Display, "default"));
        BlockDisplayChoice.Choose(false, "card", false, hasTemplate: false, hasDefaultDisplay: false).ShouldBe(new BlockChoice(BlockRendering.Renderer));
        BlockDisplayChoice.Choose(true, "card", true, hasTemplate: false, hasDefaultDisplay: true).ShouldBe(new BlockChoice(BlockRendering.Renderer));
    }

    [Fact]
    public void A_body_container_shows_through_its_default_display_even_without_one_of_the_tenant()
    {
        BlockDisplayChoice.Choose(false, null, false, false, false, container: true).ShouldBe(new BlockChoice(BlockRendering.Display, "default"));
        BlockDisplayChoice.IsContainer(Block("a", "block.body")).ShouldBeTrue();
        BlockDisplayChoice.IsContainer(Block("a", "block.section")).ShouldBeTrue();
        BlockDisplayChoice.IsContainer(Block("a", "block.quote")).ShouldBeFalse();
        BlockDisplayChoice.IsContainer(Block("a", "block.gallery") with { Children = [Block("b", "block.image")] }).ShouldBeTrue();
    }

    [Theory]
    [InlineData("card", true)]
    [InlineData("list-item", true)]
    [InlineData("template-12", true)]
    [InlineData("Card", false)]
    [InlineData("card--x", false)]
    [InlineData("", false)]
    public void Display_keys_follow_DynamicFields_rule(string key, bool valid) => BlockDisplayChoice.IsKey(key).ShouldBe(valid);

    [Fact]
    public void Named_displays_are_gathered_per_content_from_every_view()
    {
        var mobile = new DView([new DRegion("body", "Section")],
            [new DPlacement("content:a", "body", 0, Display: "card"), new DPlacement("content:b", "body", 1), new DPlacement("prop:headline", "body", 2)]);
        var desktop = new DView([new DRegion("body", "Section")], [new DPlacement("content:a", "body", 0, Display: "teaser")]);

        var named = BlockDisplayChoice.Named(new DViews(mobile, DView.Inherit(Views.Mobile), desktop, DView.Inherit(Views.Mobile)));

        named.Keys.ShouldBe(["a"]);
        named["a"].ShouldBe(["card", "teaser"], ignoreOrder: true);
    }

    [Fact]
    public void A_placement_with_a_display_is_not_shaped_by_its_old_template()
    {
        var mobile = new DView([new DRegion("body", "Section")],
            [new DPlacement("content:a", "body", 0, BlockTemplateId: 4, Display: "template-4"), new DPlacement("content:b", "body", 1, BlockTemplateId: 5)]);

        BlockDisplayChoice.Templated(new DViews(mobile, DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile)))
            .ShouldBe(["b"]);
    }

    [Fact]
    public void A_template_in_any_web_view_counts_and_inheritance_is_followed()
    {
        var mobile = new DView([new DRegion("body", "Section")],
            [new DPlacement("content:a", "body", 0, BlockTemplateId: 4), new DPlacement("content:b", "body", 1), new DPlacement("prop:headline", "body", 2, BlockTemplateId: 5)]);
        var desktop = new DView([new DRegion("body", "Section")], [new DPlacement("content:b", "body", 0), new DPlacement("content:c", "body", 1, BlockTemplateId: 6)]);
        var amp = new DView([new DRegion("body", "Section")], [new DPlacement("content:d", "body", 0, BlockTemplateId: 7)]);

        var templated = BlockDisplayChoice.Templated(new DViews(mobile, DView.Inherit(Views.Mobile), desktop, amp));

        templated.ShouldBe(["a", "c"], ignoreOrder: true); // not a value (prop:), not the AMP view's
        BlockDisplayChoice.Templated(null).ShouldBeEmpty();
    }

    [Fact]
    public void The_view_picks_the_display_tree()
    {
        BlockDisplayChoice.DeviceOf(Views.Mobile).ShouldBe(Device.Mobile);
        BlockDisplayChoice.DeviceOf(Views.Tablet).ShouldBe(Device.Tablet);
        BlockDisplayChoice.DeviceOf(Views.Desktop).ShouldBe(Device.Desktop);
        BlockDisplayChoice.DeviceOf(Views.Amp).ShouldBe(Device.Default);
    }

    [Fact]
    public void A_block_becomes_the_renderer_s_content_with_its_children()
    {
        var block = new RenderBlock("c-1", "n-1", "block.gallery", 3, JsonDocument.Parse("""{"title":"T"}""").RootElement, Empty,
            [new RenderBlock("n-2", "n-2", "block.image", 2, Empty, Empty)]);

        var content = BlockDisplayChoice.ToContent(block);

        content.Field.ShouldBe("block.gallery");
        content.FieldVersion.ShouldBe(3);
        content.NodeId.ShouldBe("n-1");
        content.Content.GetProperty("title").GetString().ShouldBe("T");
        content.Children!.ShouldHaveSingleItem().Field.ShouldBe("block.image");
    }

    // ───────────── loading the displays ─────────────

    private sealed class FakeSource(params string[] withDefault) : IRenderCatalogSource
    {
        public int Resolves { get; private set; }
        public bool Fail { get; init; }

        /// <summary>Refuse draft asks (a user without dynamicfields.displays).</summary>
        public bool RefuseDrafts { get; init; }

        /// <summary>Other displays the fields have: "field/key".</summary>
        public string[] Others { get; init; } = [];

        public List<DisplayRequest> Asked { get; } = [];

        public Task<RenderField?> FieldAsync(string key, int version, CancellationToken ct = default) =>
            Fail ? throw new HttpRequestException("down")
                : Task.FromResult<RenderField?>(new RenderField(key, version, key, "Thing", []));

        public Task<IReadOnlyList<DisplayResolution>> ResolveAsync(IReadOnlyList<DisplayRequest> requests, CancellationToken ct = default)
        {
            Resolves++;
            Asked.AddRange(requests);
            if (RefuseDrafts && requests.Any(r => r.Draft)) throw new HttpRequestException("no drafts", null, System.Net.HttpStatusCode.Forbidden);
            IReadOnlyList<DisplayResolution> answers = [.. requests.Select(r => new DisplayResolution(r.Field, r.Version, r.Display, true,
                (withDefault.Contains(r.Field) && r.Display == "default") || Others.Contains(r.Field + "/" + r.Display)
                    ? [new ResolvedDisplay(r.Display, 1, null, null, new DisplayTrees(new DisplayNode { Kind = "stack" }))]
                    : []))];
            return Task.FromResult(answers);
        }
    }

    private static RenderBlock Block(string id, string field) => new(id, "n-" + id, field, 1, Empty, Empty);

    private static RenderDocument Document(params RenderBlock[] blocks) => new("article", "en", "Post", Empty, blocks);

    [Fact]
    public async Task A_field_with_a_default_display_shows_through_it_the_others_as_before()
    {
        var displays = new StudioDisplays(new FakeSource("block.quote"));
        var changed = 0;
        displays.Changed += () => changed++;
        var quote = Block("a", "block.quote");
        var text = Block("b", "block.text");

        (await displays.LoadAsync(Document(quote, text))).ShouldBeTrue();

        changed.ShouldBe(1);
        displays.Choose(quote, amp: false, null, new HashSet<string>()).ShouldBe(new BlockChoice(BlockRendering.Display, "default"));
        displays.Choose(text, amp: false, null, new HashSet<string>()).ShouldBe(new BlockChoice(BlockRendering.Renderer));
        displays.Choose(quote, amp: false, null, new HashSet<string> { "a" }).Rendering.ShouldBe(BlockRendering.Template);
        displays.Choose(quote, amp: true, null, new HashSet<string>()).Rendering.ShouldBe(BlockRendering.Renderer);
    }

    [Fact]
    public async Task Each_field_version_is_asked_once()
    {
        var source = new FakeSource("block.quote");
        var displays = new StudioDisplays(source);
        await displays.LoadAsync(Document(Block("a", "block.quote"), Block("b", "block.quote")));
        var asked = source.Resolves;

        (await displays.LoadAsync(Document(Block("a", "block.quote")))).ShouldBeFalse(); // nothing new

        source.Resolves.ShouldBe(asked);
    }

    [Fact]
    public async Task Without_DynamicFields_every_block_shows_as_before()
    {
        var displays = new StudioDisplays(new FakeSource("block.quote") { Fail = true });
        var quote = Block("a", "block.quote");

        (await displays.LoadAsync(Document(quote))).ShouldBeFalse();

        displays.Choose(quote, amp: false, null, new HashSet<string>()).Rendering.ShouldBe(BlockRendering.Renderer);
    }

    [Fact]
    public async Task The_displays_placements_name_are_loaded_as_drafts_and_chosen_first()
    {
        var source = new FakeSource("block.quote") { Others = ["block.quote/card"] };
        var displays = new StudioDisplays(source);
        var quote = Block("a", "block.quote");

        await displays.LoadAsync(Document(quote), new Dictionary<string, IReadOnlySet<string>> { ["a"] = new HashSet<string> { "card", "teaser" } });

        source.Asked.Select(r => r.Display).Distinct().ShouldBe(["default", "card", "teaser"], ignoreOrder: true);
        source.Asked.ShouldAllBe(r => r.Draft);
        displays.Drafts.ShouldBeTrue();
        displays.Choose(quote, false, "card", new HashSet<string> { "a" }).ShouldBe(new BlockChoice(BlockRendering.Display, "card"));
        displays.Choose(quote, false, "teaser", new HashSet<string>()).ShouldBe(new BlockChoice(BlockRendering.Display, "default")); // no teaser: the default
    }

    [Fact]
    public async Task A_user_refused_drafts_gets_the_published_displays()
    {
        var source = new FakeSource("block.quote") { RefuseDrafts = true };
        var displays = new StudioDisplays(source);
        var quote = Block("a", "block.quote");

        (await displays.LoadAsync(Document(quote))).ShouldBeTrue();

        displays.Drafts.ShouldBeFalse();
        source.Asked.ShouldContain(r => !r.Draft);
        displays.HasDefault(quote).ShouldBeTrue();
    }
}

/// <summary>The canvas's page with a block shown through its default display (DesignBody's Override, then DisplayBlock).</summary>
public class DisplayBlockRenderTests
{
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact]
    public async Task The_display_replaces_only_its_block_and_keeps_the_canvas_attributes()
    {
        var document = new RenderDocument("post.news", "en", "A post", Json("{}"),
        [
            new RenderBlock("q1", "n-q1", "block.quote", 1, Json("""{ "text": "Said by display" }"""), Json("{}")),
            new RenderBlock("p1", "n-p1", "block.paragraph", 1, Json("""{ "text": "Plain paragraph" }"""), Json("{}"))
        ]);
        var web = new DView([new DRegion("body", "Section")], [new DPlacement("content:q1", "body", 0), new DPlacement("content:p1", "body", 1)]);
        var page = RenderMapping.Page(document, RenderMapping.Design(new DViews(web, DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile))), Views.Mobile);

        var catalog = new RenderCatalog()
            .Add(new RenderField("block.quote", 1, "Quote", "Quotation", [new RenderProperty("text", "Text", PropertyKind.Text)]))
            .Add("block.quote", 1, "default", new ResolvedDisplay("default", 1, null, null,
                new DisplayTrees(new DisplayNode { Kind = "stack", Nodes = [new DisplayNode { Kind = "value", Property = "text", As = "text" }] })));
        soft.square.net.ContentDesigner.Rendering.BlockOverride show = (node, amp) =>
            node.Block.FieldKey == "block.quote" && !amp
                ? builder =>
                {
                    builder.OpenComponent<soft.square.net.Module.ContentDesigner.Panels.DisplayBlock>(0);
                    builder.AddComponentParameter(1, "Node", node);
                    builder.AddComponentParameter(2, "Catalog", catalog);
                    builder.CloseComponent();
                }
                : null;

        var services = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(new Microsoft.Extensions.DependencyInjection.ServiceCollection());
        await using var renderer = new Microsoft.AspNetCore.Components.Web.HtmlRenderer(services, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<soft.square.net.ContentDesigner.Rendering.DesignBody>(
                Microsoft.AspNetCore.Components.ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    ["Page"] = page,
                    ["Override"] = show
                }));
            return output.ToHtmlString();
        });

        html.ShouldContain("Said by display");
        html.ShouldContain("data-cd-display=\"default\"");
        html.ShouldContain("data-block-id=\"content:q1\"");
        html.ShouldContain("Plain paragraph"); // the paragraph keeps its block renderer
        html.IndexOf("data-cd-display", StringComparison.Ordinal).ShouldBeLessThan(html.IndexOf("Said by display", StringComparison.Ordinal));
    }
}
