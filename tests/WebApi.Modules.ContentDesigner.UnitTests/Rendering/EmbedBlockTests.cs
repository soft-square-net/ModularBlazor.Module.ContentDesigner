using System.Text.RegularExpressions;
using soft.square.net.ContentDesigner.Rendering;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.DynamicFields.Rendering.Embeds;
using soft.square.net.DynamicFields.Rendering.Host;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Rendering;

/// <summary>
/// block.embed (DynamicFields' Embed kind, research #19): on the web page a consent placeholder that loads nothing of the
/// provider (its player waits in an inert template, the page carries the consent script and the placeholder's look); on
/// AMP the provider's component with its extension script; a provider the tenant turned off is a link. The workbench
/// finds the addresses in the document.
/// </summary>
public class EmbedBlockTests
{
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private const string YouTube = "https://youtu.be/dQw4w9WgXcQ", Tweet = "https://x.com/newsroom/status/1234567890123";

    private static RenderDocument Document(string culture = "en", IReadOnlySet<string>? providers = null) =>
        new("post.news", culture, "Budget day", Json(new { headline = "Budget day" }),
        [
            new RenderBlock("e1", "n-e1", "block.embed", 1, Json(new { url = YouTube, caption = "The minister explains" }), Json(new { })),
            new RenderBlock("e2", "n-e2", "block.embed", 1, Json(new { url = Tweet }), Json(new { }))
        ], RenderDocument.DirectionOf(culture), CanonicalUrl: "https://news.example/en/news/budget-day",
            Embeds: new Dictionary<string, RenderEmbed> { [YouTube] = new("The <b>budget</b> explained", "Newsroom TV") },
            EmbedProviders: providers);

    private static RenderDesign Design()
    {
        var view = new RenderView([new RenderRegion("main", "Section")], [new RenderPlacement("content:e1", "main", 0), new RenderPlacement("content:e2", "main", 1)]);
        return new RenderDesign(view, view, view, view);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ar")]
    public async Task TheWebPageShowsAConsentPlaceholderAndLoadsNothingOfTheProvider(string culture)
    {
        var html = (await Bench.Renderer().CanonicalAsync(Document(culture), Design(), new RenderSettings())).Html;

        Regex.Matches(html, "<figure[^>]*data-df-embed=\"\"[^>]*data-df-provider=\"(\\w+)\"").Select(m => m.Groups[1].Value).ShouldBe(["youtube", "x"]);
        // No frame outside the templates, no provider script, no image of the provider.
        Regex.Replace(html, "<template data-df-embed-frame>.*?</template>", "", RegexOptions.Singleline).ShouldNotContain("<iframe");
        html.ShouldNotContain("platform.twitter.com/widgets.js");
        html.ShouldNotContain("ytimg");
        html.ShouldContain("https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ");
        html.ShouldContain("The &lt;b&gt;budget&lt;/b&gt; explained");
        html.ShouldContain(EmbedMarkup.ConsentScript);
        html.ShouldContain(EmbedStyles.Web);
        html.ShouldContain("The minister explains");
        if (culture == "ar") html.ShouldContain("عرض المحتوى");
    }

    [Fact]
    public async Task TheAmpPageUsesTheProvidersComponentsAndPassesTheChecks()
    {
        var page = await Bench.Renderer().AmpAsync(Document(), Design(), new RenderSettings());

        page.AmpIssues.ShouldBeEmpty(string.Join("; ", page.AmpIssues.Select(i => i.Message)));
        page.Html.ShouldContain("<amp-youtube width=\"16\" height=\"9\" layout=\"responsive\" data-videoid=\"dQw4w9WgXcQ\"");
        page.Html.ShouldContain("data-tweetid=\"1234567890123\"");
        page.Html.ShouldContain("custom-element=\"amp-youtube\"");
        page.Html.ShouldContain("custom-element=\"amp-twitter\"");
        page.Html.ShouldNotContain(EmbedMarkup.ConsentScript);
    }

    [Fact]
    public async Task AProviderTheTenantTurnedOffIsALink()
    {
        var html = (await Bench.Renderer().CanonicalAsync(Document(providers: new HashSet<string> { "x" }), Design(), new RenderSettings())).Html;
        html.ShouldContain($"<a data-df-embed-link href=\"{YouTube}\" rel=\"noopener nofollow external\">");
        Regex.Matches(html, "data-df-provider=\"(\\w+)\"").Select(m => m.Groups[1].Value).ShouldBe(["x"]);
    }

    [Fact]
    public void TheWorkbenchFindsTheEmbedAddresses()
    {
        var embed = new FieldVersionInfo("block.embed", 1, "WebPageElement",
            [new FieldValueInfo("url", "Address", "Embed", true, false, null), new FieldValueInfo("caption", "Caption", "Text", false, false, null)], []);
        var document = Json(new
        {
            schemaId = "post.news", schemaVersion = 1, content = new { headline = "x" },
            children = new object[]
            {
                new { id = "a", schemaId = "block.embed", schemaVersion = 1, content = new { url = YouTube } },
                new { id = "b", schemaId = "block.embed", schemaVersion = 1, content = new { url = YouTube } },
                new { id = "c", schemaId = "block.embed", schemaVersion = 1, content = new { url = Tweet } }
            }
        });
        var fields = new PostFields(null, new Dictionary<string, FieldVersionInfo> { [PostFields.Key("block.embed", 1)] = embed });
        DesignWorkbench.EmbedUrls(document, fields).ShouldBe([YouTube, Tweet]);
    }
}
