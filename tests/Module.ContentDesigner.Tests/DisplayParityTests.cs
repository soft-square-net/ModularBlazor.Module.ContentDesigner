using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using soft.square.net.ContentDesigner.Rendering;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.Module.ContentDesigner.Panels;
using RenderBlock = soft.square.net.ContentDesigner.Rendering.Model.RenderBlock;
using RenderDocument = soft.square.net.ContentDesigner.Rendering.Model.RenderDocument;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>A block shown through a display has the same markup on the studio canvas and on a served page.</summary>
public class DisplayParityTests
{
    private static readonly RenderCatalog Catalog = new RenderCatalog()
        .Add(new RenderField("block.quote", 1, "Quote", "Quotation", [new RenderProperty("text", "Text", PropertyKind.Text)]))
        .Add("block.quote", 1, "default", Display("default"))
        .Add("block.quote", 1, "card", Display("card"));

    private static ResolvedDisplay Display(string key) => new(key, 1, null, null,
        new DisplayTrees(new DisplayNode { Kind = "stack", Nodes = [new DisplayNode { Kind = "value", Property = "text", As = "text" }] }));

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static PageRenderer Renderer(BlockOverride blocks) =>
        new(new ServiceCollection().BuildServiceProvider(), NullLoggerFactory.Instance) { Blocks = blocks };

    private static PageModel Page(string? named, bool templated = false)
    {
        var document = new RenderDocument("post.news", "en", "A post", Json("{}"),
            [new RenderBlock("q1", "n-q1", "block.quote", 1, Json("""{ "text": "Said" }"""), Json("""{ "tone": "muted" }"""))]);
        var web = new DView([new DRegion("body", "Section")], [new DPlacement("content:q1", "body", 0, Display: named, BlockTemplateId: templated ? 4 : null)]);
        var views = new DViews(web, DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile));
        var design = RenderMapping.Design(views, templated ? new Dictionary<int, soft.square.net.ContentDesigner.Rendering.Model.RenderBlockTemplate> { [4] = new([], [], new Dictionary<string, string>()) } : null);
        return ResponsiveMerge.Merge(document, design);
    }

    private static RenderFragment Canvas(BlockNode node) => builder =>
    {
        builder.OpenComponent<DisplayBlock>(0);
        builder.AddComponentParameter(1, nameof(DisplayBlock.Node), node);
        builder.AddComponentParameter(2, nameof(DisplayBlock.Catalog), Catalog);
        builder.AddComponentParameter(3, nameof(DisplayBlock.Display), node.Display ?? "default");
        builder.AddComponentParameter(4, nameof(DisplayBlock.Culture), "en");
        builder.CloseComponent();
    };

    /// <summary>The markup without what only the studio writes.</summary>
    private static string Comparable(string html) =>
        Regex.Replace(Regex.Replace(html, """\s(data-cd-[a-z-]+|data-block-[a-z-]+|data-edit-[a-z-]+|data-has-text)(="[^"]*")?""", ""), @">\s+<", "><").Trim();

    [Theory]
    [InlineData(null)]
    [InlineData("card")]
    public async Task The_server_draws_the_display_the_canvas_draws(string? named)
    {
        var page = Page(named);
        var settings = RenderMapping.Settings(null);

        var canvas = await Renderer((node, amp) => Canvas(node)).RenderBodyAsync(page, settings);
        var server = await Renderer(new DisplayBlocks(Catalog, "en").Block).RenderBodyAsync(page, settings);

        canvas.ShouldContain($"data-cd-display=\"{named ?? "default"}\"");
        server.ShouldContain("Said");
        server.ShouldNotContain("data-cd-");
        Comparable(server).ShouldBe(Comparable(canvas));
    }

    [Fact]
    public async Task A_field_the_catalog_does_not_hold_keeps_its_block_renderer()
    {
        var page = Page(null);
        var settings = RenderMapping.Settings(null);
        var plain = await new PageRenderer(new ServiceCollection().BuildServiceProvider(), NullLoggerFactory.Instance).RenderBodyAsync(page, settings);

        (await Renderer(new DisplayBlocks(new RenderCatalog(), "en").Block).RenderBodyAsync(page, settings)).ShouldBe(plain);
    }

    [Fact]
    public void The_AMP_view_and_an_old_block_template_keep_the_block_renderer()
    {
        var blocks = new DisplayBlocks(Catalog, "en");

        blocks.Block(Page(null).Children.SelectMany(Blocks).Single(), amp: true).ShouldBeNull();
        var templated = Page(null, templated: true).Children.SelectMany(Blocks).Single();
        templated.Templated.ShouldBeTrue();
        blocks.Block(templated, amp: false).ShouldBeNull();
    }

    private static IEnumerable<BlockNode> Blocks(PageNode node) => node switch
    {
        BlockNode block => [block],
        RegionNode region => region.Children.SelectMany(Blocks),
        _ => []
    };
}
