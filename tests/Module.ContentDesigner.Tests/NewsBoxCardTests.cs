using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Model;
using RenderBlock = soft.square.net.ContentDesigner.Rendering.Model.RenderBlock;
using RenderDocument = soft.square.net.ContentDesigner.Rendering.Model.RenderDocument;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// Proposal #20 on the canvas: a factbox (WPSideBar) and a correction note (CorrectionComment) shown through their
/// display are DynamicFields' preview cards: the wrapper is the box (<c>aside[data-df-box]</c>, the note's kind, the
/// factbox's title as its name) marked <c>data-df-preview-card</c>, and it keeps the block's own attributes (selection,
/// tokens). Any other block keeps its <c>div</c>.
/// </summary>
public class NewsBoxCardTests
{
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static DisplayNode Value(string property, string? @as = null) => new() { Kind = "value", Property = property, As = @as };

    private static async Task<string> RenderAsync(RenderBlock block)
    {
        var document = new RenderDocument("post.news", "en", "A post", Json(new { }), [block]);
        var web = new DView([new DRegion("body", "Section")], [new DPlacement("content:" + block.Id, "body", 0)]);
        var page = RenderMapping.Page(document, RenderMapping.Design(new DViews(web, DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile))), Views.Mobile);

        var catalog = new RenderCatalog()
            .Add(new RenderField("block.factbox", 1, "Factbox", "WPSideBar",
                [new RenderProperty("title", "Title", PropertyKind.Text, SchemaProperty: "name"), new RenderProperty("items", "Facts", PropertyKind.Text)]))
            .Add("block.factbox", 1, "default", new ResolvedDisplay("default", 1, null, null,
                new DisplayTrees(new DisplayNode { Kind = "stack", Nodes = [Value("title", "heading"), Value("items", "list")] })))
            .Add(new RenderField("block.correction", 1, "Correction", "CorrectionComment",
                [new RenderProperty("kind", "Kind", PropertyKind.Choice), new RenderProperty("text", "Text", PropertyKind.Text, SchemaProperty: "text")]))
            .Add("block.correction", 1, "default", new ResolvedDisplay("default", 1, null, null,
                new DisplayTrees(new DisplayNode { Kind = "stack", Nodes = [Value("text")] })))
            .Add(new RenderField("block.quote", 1, "Quote", "Quotation", [new RenderProperty("text", "Text", PropertyKind.Text)]))
            .Add("block.quote", 1, "default", new ResolvedDisplay("default", 1, null, null,
                new DisplayTrees(new DisplayNode { Kind = "stack", Nodes = [Value("text")] })));
        soft.square.net.ContentDesigner.Rendering.BlockOverride show = (node, amp) => builder =>
        {
            builder.OpenComponent<soft.square.net.Module.ContentDesigner.Panels.DisplayBlock>(0);
            builder.AddComponentParameter(1, "Node", node);
            builder.AddComponentParameter(2, "Catalog", catalog);
            builder.CloseComponent();
        };

        var services = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(new Microsoft.Extensions.DependencyInjection.ServiceCollection());
        await using var renderer = new Microsoft.AspNetCore.Components.Web.HtmlRenderer(services, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        return await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<soft.square.net.ContentDesigner.Rendering.DesignBody>(
                Microsoft.AspNetCore.Components.ParameterView.FromDictionary(new Dictionary<string, object?> { ["Page"] = page, ["Override"] = show }))).ToHtmlString());
    }

    [Fact]
    public async Task A_factbox_is_a_sidebar_card_named_by_its_title()
    {
        var html = await RenderAsync(new RenderBlock("f1", "n-f1", "block.factbox", 1,
            Json(new { title = "Key facts", items = new[] { "Founded: 1952", "Staff: 40,000" } }), Json(new { })));

        html.ShouldContain("<aside");
        html.ShouldContain("data-df-box=\"sidebar\"");
        html.ShouldContain("aria-label=\"Key facts\"");
        html.ShouldContain("data-df-preview-card");
        html.ShouldContain("data-mb-block=\"block.factbox\""); // the block's own attributes stay, for selecting and dragging
        html.ShouldContain("data-df-list");
        html.ShouldContain("Staff: 40,000");
    }

    [Theory]
    [InlineData("correction")]
    [InlineData("update")]
    [InlineData("clarification")]
    public async Task A_correction_is_a_note_card_of_its_kind(string kind)
    {
        var html = await RenderAsync(new RenderBlock("c1", "n-c1", "block.correction", 1, Json(new { kind, text = "Fixed." }), Json(new { })));

        html.ShouldContain("role=\"note\"");
        html.ShouldContain("data-df-box=\"note\"");
        html.ShouldContain($"data-df-note=\"{kind}\"");
        html.ShouldContain("data-df-preview-card");
        html.ShouldContain("Fixed.");
    }

    [Fact]
    public async Task Any_other_block_keeps_its_div()
    {
        var html = await RenderAsync(new RenderBlock("q1", "n-q1", "block.quote", 1, Json(new { text = "Words." }), Json(new { })));

        html.ShouldNotContain("<aside");
        html.ShouldNotContain("data-df-preview-card");
        html.ShouldContain("Words.");
    }
}
