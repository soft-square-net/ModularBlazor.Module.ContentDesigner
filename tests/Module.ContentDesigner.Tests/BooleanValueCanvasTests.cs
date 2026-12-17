using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using soft.square.net.ContentDesigner.Rendering;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.Module.ContentDesigner.Studio;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>A yes-or-no value on the canvas: answered in the page's language, as on the page readers get.</summary>
public class BooleanValueCanvasTests
{
    [Theory]
    [InlineData("ar", Views.Mobile, true, "نعم")]
    [InlineData("ar", Views.Mobile, false, "لا")]
    [InlineData("ar", Views.Amp, true, "نعم")]
    [InlineData("ar", Views.Amp, false, "لا")]
    [InlineData("en", Views.Mobile, true, "Yes")]
    [InlineData("en", Views.Mobile, false, "No")]
    [InlineData("en", Views.Amp, true, "Yes")]
    [InlineData("en", Views.Amp, false, "No")]
    public async Task A_yes_or_no_value_is_answered_in_the_pages_language(string culture, string view, bool value, string answer)
    {
        var document = new RenderDocument("post.event", culture, "Book fair", JsonSerializer.SerializeToElement(new { free = value }), [],
            RenderDocument.DirectionOf(culture),
            Values: new Dictionary<string, RenderValue> { ["free"] = new("Boolean", "Free entry") });
        var design = RenderMapping.Design(new DViews(
            new DView([new DRegion("main", "Section")], [new DPlacement("prop:free", "main", 0)]),
            DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile)));
        var page = RenderMapping.Page(document, design, view);

        await using var services = new ServiceCollection().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, NullLoggerFactory.Instance);
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<DesignBody>(ParameterView.FromDictionary(new Dictionary<string, object?> { ["Page"] = page }))).ToHtmlString());

        var text = System.Net.WebUtility.HtmlDecode(html);
        text.ShouldContain("data-block-id=\"prop:free\"");
        text.ShouldContain($">{answer}</p>");
        text.ShouldNotContain(value ? ">true<" : ">false<");
    }
}
