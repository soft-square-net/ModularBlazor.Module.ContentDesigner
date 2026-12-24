using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using soft.square.net.ContentDesigner.Rendering;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.Module.ContentDesigner.Panels;
using soft.square.net.Module.ContentDesigner.Studio;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>The canvas's view of a rich text block: formatted through the sanitizer, with a button for its HTML code.</summary>
public class HtmlBlockViewTests
{
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static async Task<string> Render(string text)
    {
        var document = new RenderDocument("post.news", "en", "A post", Json("{}"),
            [new RenderBlock("p1", "n-p1", "block.paragraph", 1, Json(JsonSerializer.Serialize(new { text })), Json("{}"))]);
        var page = RenderMapping.Page(document, RenderMapping.Design(new DViews(
            new DView([new DRegion("body", "Section")], [new DPlacement("content:p1", "body", 0)]),
            DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile))), Views.Mobile);
        var node = FindBlock(page.Children);
        var context = new BlockContext(node, document, new RenderSettings(), amp: false, page);

        await using var services = new ServiceCollection().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, NullLoggerFactory.Instance);
        return await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<HtmlBlockView>(ParameterView.FromDictionary(new Dictionary<string, object?> { ["Context"] = context }))).ToHtmlString());
    }

    private static BlockNode FindBlock(IEnumerable<PageNode> nodes)
    {
        foreach (var node in nodes)
        {
            if (node is BlockNode block) return block;
            if (node is RegionNode region && FindBlock(region.Children) is { } inner) return inner;
        }
        return null!;
    }

    [Fact]
    public async Task The_value_shows_formatted_and_sanitized_with_a_code_button()
    {
        var html = await Render("<p>The crowd <b>was</b> <a href=\"javascript:alert(1)\">large</a>.</p><script>alert(2)</script><img src=x onerror=alert(3)>");

        html.ShouldContain("<b>was</b>");
        html.ShouldNotContain("&lt;b&gt;");
        html.ShouldNotContain("script");
        html.ShouldNotContain("onerror");
        html.ShouldNotContain("javascript:");
        html.ShouldContain("data-cd-html=\"view\"");
        html.ShouldContain("aria-label=\"Show HTML code\"");
        html.ShouldContain("aria-pressed=\"false\"");
        html.ShouldContain("data-block-id=\"content:p1\""); // the canvas still selects and drags it
    }

    [Theory]
    [InlineData("Plain words", false)]
    [InlineData("a < b and c > d", false)]
    [InlineData("The crowd <b>was</b> large.", true)]
    [InlineData("<p>One</p>", true)]
    [InlineData(null, false)]
    public void Only_values_with_markup_are_shown_as_HTML(string? text, bool markup) => CanvasHtml.HasMarkup(text).ShouldBe(markup);

    [Theory]
    [InlineData("<p>The <strong>old</strong> town &amp; its port</p><p>Today</p>", "The old town & its port Today")]
    [InlineData("a < b and c > d", "a < b and c > d")]
    [InlineData("Fish &amp; chips", "Fish &amp; chips")] // plain text is not HTML: it stays as typed
    [InlineData("<p><br></p>", "")]
    public void Titles_show_the_words_of_rich_text(string text, string words) => CanvasHtml.PlainText(text).ShouldBe(words);
}
