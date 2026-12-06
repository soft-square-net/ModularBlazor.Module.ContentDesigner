using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Model;
using RenderBlock = soft.square.net.ContentDesigner.Rendering.Model.RenderBlock;
using RenderDocument = soft.square.net.ContentDesigner.Rendering.Model.RenderDocument;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// A top-level heading or text block shown through a display: its wrapper holds the display's elements, which Blazor
/// keeps patching, so MudCanvas must never edit the wrapper's text. The canvas edits the value's element inside it.
/// </summary>
public class TopLevelTextDisplayTests
{
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static async Task<string> RenderAsync(string field, bool editable)
    {
        var document = new RenderDocument("post.news", "en", "A post", Json("{}"),
            [new RenderBlock("h1", "n-h1", field, 1, Json("""{ "text": "Shown by a display" }"""), Json("{}"))]);
        var web = new DView([new DRegion("body", "Section")], [new DPlacement("content:h1", "body", 0)]);
        var page = RenderMapping.Page(document, RenderMapping.Design(new DViews(web, DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile))), Views.Mobile, _ => editable);

        var catalog = new RenderCatalog()
            .Add(new RenderField(field, 1, "Heading", "Heading", [new RenderProperty("text", "Text", PropertyKind.Text)]))
            .Add(field, 1, "default", new ResolvedDisplay("default", 1, null, null,
                new DisplayTrees(new DisplayNode { Kind = "stack", Nodes = [new DisplayNode { Kind = "value", Property = "text", As = "text" }] })));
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
        {
            var output = await renderer.RenderComponentAsync<soft.square.net.ContentDesigner.Rendering.DesignBody>(
                Microsoft.AspNetCore.Components.ParameterView.FromDictionary(new Dictionary<string, object?> { ["Page"] = page, ["Override"] = show }));
            return output.ToHtmlString();
        });
    }

    [Theory]
    [InlineData("block.heading")]
    [InlineData("block.text")]
    public async Task The_wrapper_is_not_edited_in_place_but_names_the_value_to_edit(string field)
    {
        var html = await RenderAsync(field, editable: true);

        html.ShouldContain("data-block-id=\"content:h1\"");
        html.ShouldContain("data-df-property=\"text\"");
        html.ShouldNotContain("data-has-text"); // module.js stamps it on the value's element, not on the wrapper
        html.ShouldNotContain("data-edit-key");
        html.ShouldContain("data-cd-text=\"text\"");
    }

    [Fact]
    public async Task A_block_that_may_not_be_edited_names_no_value()
    {
        var html = await RenderAsync("block.heading", editable: false);

        html.ShouldNotContain("data-cd-text");
        html.ShouldNotContain("data-has-text");
    }
}
