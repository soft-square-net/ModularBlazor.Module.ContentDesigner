using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Model;
using RenderBlock = soft.square.net.ContentDesigner.Rendering.Model.RenderBlock;
using RenderDocument = soft.square.net.ContentDesigner.Rendering.Model.RenderDocument;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// Rich text a display shows on the canvas (a paragraph through its display, inside a body) has the code button, as a
/// block HtmlBlockView shows: before, the display took over and the button never showed.
/// </summary>
public class StudioHtmlCodeTests
{
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static async Task<string> RenderAsync(string text)
    {
        var paragraph = new RenderBlock("p1", "n-p1", "block.paragraph", 1, Json(JsonSerializer.Serialize(new { text })), Json("{}"));
        var document = new RenderDocument("post.news", "en", "A post", Json("{}"),
            [new RenderBlock("b1", "n-b1", "block.body", 1, Json("{}"), Json("{}"), [paragraph])]);
        var web = new DView([new DRegion("body", "Section")], [new DPlacement("content:b1", "body", 0)]);
        var page = RenderMapping.Page(document, RenderMapping.Design(new DViews(web, DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile))), Views.Mobile);

        var catalog = new RenderCatalog()
            .Add(new RenderField("block.body", 1, "Body", "Body", []))
            .Add("block.body", 1, "default", new ResolvedDisplay("default", 1, null, null,
                new DisplayTrees(new DisplayNode { Kind = "stack", Nodes = [new DisplayNode { Kind = "children" }] })))
            .Add(new RenderField("block.paragraph", 1, "Paragraph", "Paragraph", [new RenderProperty("text", "Text", PropertyKind.RichText)]))
            .Add("block.paragraph", 1, "default", new ResolvedDisplay("default", 1, null, null,
                new DisplayTrees(new DisplayNode { Kind = "stack", Nodes = [new DisplayNode { Kind = "value", Property = "text", As = "rich" }] })));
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
    public async Task Rich_text_inside_a_displayed_body_has_the_code_button()
    {
        var html = await RenderAsync("<p>The crowd <b>was</b> <a href=\"javascript:alert(1)\">large</a>.</p><script>alert(2)</script>");

        html.ShouldContain("data-cd-html=\"view\"");
        html.ShouldContain("data-cd-html-toggle");
        html.ShouldContain("aria-label=\"Show HTML code\"");
        html.ShouldContain("aria-pressed=\"false\"");
        html.ShouldContain("<div class=\"cd-html__view\"><p>The crowd <b>was</b> <a>large</a>.</p></div>");
        // The code view: the sanitized HTML as text, hidden until the button shows it.
        html.ShouldContain("hidden><code>&lt;p&gt;The crowd &lt;b&gt;was&lt;/b&gt; &lt;a&gt;large&lt;/a&gt;.&lt;/p&gt;</code></pre>");
        html.ShouldNotContain("alert(");
    }

    [Fact]
    public async Task Plain_text_has_no_button()
    {
        var html = await RenderAsync("Just words");

        html.ShouldContain("Just words");
        html.ShouldNotContain("data-cd-html");
    }
}
