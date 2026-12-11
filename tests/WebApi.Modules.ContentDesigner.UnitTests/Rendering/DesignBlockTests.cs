using soft.square.net.ContentDesigner.Rendering.Model;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Rendering;

/// <summary>
/// Blocks the design holds itself (<c>block:{id}</c>, the studio's insert op): the design rules, and what every view writes
/// (the web page and the AMP page: plain links, no style attribute, no script address).
/// </summary>
public class DesignBlockTests
{
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static readonly JsonElement Data = Json(new
    {
        items = new object[]
        {
            new { title = "First <b>post</b>", permalink = "/en/news/first", culture = "en", postId = "1" },
            new { title = "Second", permalink = "https://news.example/en/news/second" },
            new { title = "Bad", permalink = "javascript:alert(1)" }
        }
    });

    private static RenderDesign Design(RenderBlockPart? part)
    {
        var view = new RenderView([new RenderRegion("main", "Section")],
            [new RenderPlacement("block:related-links-1", "main", 0, Block: part)]);
        return new RenderDesign(view, view, view, view);
    }

    private static RenderDocument Document(string culture = "en") =>
        new("post.news", culture, "Front", Json(new { }), [], RenderDocument.DirectionOf(culture), CanonicalUrl: "https://news.example/news/front");

    private static async Task<string> Body(bool amp, string culture = "en")
    {
        var renderer = Bench.Renderer();
        var design = Design(new RenderBlockPart("related-links", Data));
        var page = amp
            ? await renderer.AmpAsync(Document(culture), design, new RenderSettings())
            : await renderer.CanonicalAsync(Document(culture), design, new RenderSettings());
        if (amp) page.AmpIssues.ShouldBeEmpty(string.Join("; ", page.AmpIssues.Select(i => i.Message)));
        var start = page.Html.IndexOf("<article", StringComparison.Ordinal);
        return page.Html[start..page.Html.IndexOf("</body>", StringComparison.Ordinal)];
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryViewWritesTheSafeLinksAsAPlainList(bool amp)
    {
        var body = await Body(amp);

        body.ShouldContain("data-mb-template=\"related-links\"");
        body.ShouldContain("<h2 id=\"cd-block-relatedlinks1\">Related posts</h2>");
        body.ShouldContain("<a href=\"/en/news/first\" hreflang=\"en\">First &lt;b&gt;post&lt;/b&gt;</a>");
        body.ShouldContain("<a href=\"https://news.example/en/news/second\">Second</a>");
        body.ShouldNotContain("javascript:");
        body.ShouldNotContain("style=");
    }

    [Fact]
    public async Task TheHeadingIsInThePagesLanguage()
    {
        System.Net.WebUtility.HtmlDecode(await Body(amp: false, culture: "ar")).ShouldContain("مواضيع ذات صلة");
    }

    [Fact]
    public async Task ABlockWithNothingSafeToShowDrawsNothing()
    {
        var renderer = Bench.Renderer();
        var only = Json(new { items = new[] { new { title = "x", permalink = "data:text/html,hi" } } });
        var page = await renderer.CanonicalAsync(Document(), Design(new RenderBlockPart("related-links", only)), new RenderSettings());

        page.Html.ShouldNotContain("data-mb-template");
    }

    [Fact]
    public async Task ATemplateThePageDoesNotKnowIsLeftOut()
    {
        var renderer = Bench.Renderer();
        var page = await renderer.CanonicalAsync(Document(), Design(new RenderBlockPart("fancy-ad", Json(new { }))), new RenderSettings());

        page.Html.ShouldNotContain("fancy-ad");
    }

    [Fact]
    public void TheCatalogHoldsTheBuiltInTemplates() =>
        BlockCatalog.Templates.Take(2).ShouldBe([BlockCatalog.RelatedLinks, BlockCatalog.AdSlot]);

    [Fact]
    public void ABlockPartNeedsItsTemplateAndData()
    {
        var region = new Region("main", RegionKind.Section);
        var block = new Placement("block:related-links-1", "main", Block: new BlockPart("related-links", Data));

        Should.NotThrow(() => new ViewDesign([region], [block]).Checked("v"));
        new ViewDesign([region], [block]).Checked("v").AllPlacements.Single().Block!.Template.ShouldBe("related-links");
        Should.Throw<DomainException>(() => new ViewDesign([region], [block with { Block = null }]).Checked("v"));
        // The catalog is open (a client module adds templates): Core checks the id's shape, the studio and the check know the templates.
        Should.NotThrow(() => new ViewDesign([region], [block with { Block = new BlockPart("fancy-ad", Data) }]).Checked("v"));
        Should.Throw<DomainException>(() => new ViewDesign([region], [block with { Block = new BlockPart("Fancy Ad!", Data) }]).Checked("v"));
        Should.Throw<DomainException>(() => new ViewDesign([region], [block with { Block = new BlockPart("related-links", Json(new[] { 1 })) }]).Checked("v"));
        Should.Throw<DomainException>(() => new ViewDesign([region], [new Placement("prop:headline", "main", Block: block.Block)]).Checked("v"));
    }

    [Fact]
    public void ABlockPartSurvivesTheJsonRoundTripOfTheDesignDocument()
    {
        var views = new ViewDesign([new Region("main", RegionKind.Section)], [new Placement("block:related-links-1", "main", Block: new BlockPart("related-links", Data))]);

        var read = JsonSerializer.Deserialize<ViewDesign>(JsonSerializer.Serialize(views, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        read.AllPlacements.Single().Block!.Data.GetRawText().ShouldBe(Data.GetRawText());
    }
}
