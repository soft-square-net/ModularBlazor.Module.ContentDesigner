using Microsoft.AspNetCore.Components;
using soft.square.net.ContentDesigner.Rendering;
using soft.square.net.ContentDesigner.Rendering.Model;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Rendering;

/// <summary>The block catalog as a registry, and the <c>ad-slot</c> template (ads slots plan, A2-1).</summary>
public class AdSlotBlockTests
{
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static JsonElement Ad(string kind = "top-banner", string slot = "top-banner", int? after = null, object? reserve = null) =>
        Json(new Dictionary<string, object?>
        {
            ["slot"] = slot, ["kind"] = kind, ["after"] = after, ["reserve"] = reserve ?? new { mobile = 100, desktop = 250 }
        });

    private static RenderDocument Document() =>
        new("post.news", "ar", "Front", Json(new { }), [], RenderDocument.DirectionOf("ar"), CanonicalUrl: "https://news.example/news/front");

    private static RenderDesign Design(params RenderPlacement[] placements)
    {
        var view = new RenderView([new RenderRegion("main", "Section")], placements);
        return new RenderDesign(view, view, view, view);
    }

    private static RenderPlacement Block(string id, string template, JsonElement data, bool hidden = false) =>
        new($"block:{id}", "main", 0, hidden, Block: new RenderBlockPart(template, data));

    // ---- The registry ----

    [Fact]
    public void TheBuiltInTemplatesAreRegisteredAndRelatedLinksIsUnchanged()
    {
        BlockCatalog.Templates.Take(2).ShouldBe(["related-links", "ad-slot"]);
        BlockCatalog.IsTemplate("related-links").ShouldBeTrue();
        BlockCatalog.IsTemplate("fancy").ShouldBeFalse();
        BlockCatalog.RequiredPermission("related-links").ShouldBeNull();
        BlockCatalog.Find("related-links")!.AmpComponent.ShouldNotBeNull();
        BlockCatalog.Find("related-links")!.Category.ShouldBeNull();
        // The old check still says the same words for an unknown template.
        BlockCatalog.Check("fancy", Json(new { }), out var reason).ShouldBeNull();
        reason.ShouldStartWith("The studio has no block template 'fancy'");
    }

    [Fact]
    public void AdSlotNamesItsPermissionAsAStringOnly()
    {
        var template = BlockCatalog.Find("ad-slot")!;
        template.RequiredPermission.ShouldBe("ads.place");
        template.Category.ShouldBe("ads");
        template.AmpComponent.ShouldBeNull();
        BlockCatalog.RequiredPermission("ad-slot").ShouldBe("ads.place");
    }

    [Fact]
    public void AClientModuleAddsATemplateWithOneRegistration()
    {
        BlockCatalog.Register(new BlockPartTemplate("test-quote", d => d.TryGetProperty("text", out var t) ? (d, "") : (null, "A quote needs text."),
            typeof(RelatedLinksView), null, "quotes.edit"));

        BlockCatalog.IsTemplate("test-quote").ShouldBeTrue();
        BlockCatalog.Templates.ShouldContain("test-quote");
        BlockCatalog.RequiredPermission("test-quote").ShouldBe("quotes.edit");
        BlockCatalog.Check("test-quote", Json(new { text = "x" }), out _).ShouldNotBeNull();
        BlockCatalog.Check("test-quote", Json(new { }), out var reason).ShouldBeNull();
        reason.ShouldBe("A quote needs text.");
        Should.Throw<ArgumentException>(() => BlockCatalog.Register(new BlockPartTemplate("Bad Id", d => (d, ""), typeof(RelatedLinksView), null)));
    }

    // ---- The data check ----

    [Fact]
    public void AGoodAdSlotIsKeptAsItsKnownKeys()
    {
        var kept = BlockCatalog.Check("ad-slot", Json(new
        {
            slot = "in-article", kind = "in-article", after = 4, reserve = new { mobile = 250, desktop = 300 }, amp = new { size = new[] { 320, 50 } }
        }), out var reason);

        reason.ShouldBe("");
        kept.ShouldNotBeNull();
        kept.Value.GetProperty("after").GetInt32().ShouldBe(4);
        kept.Value.GetProperty("reserve").GetProperty("desktop").GetInt32().ShouldBe(300);
        kept.Value.GetProperty("amp").GetProperty("size")[0].GetInt32().ShouldBe(320);
    }

    [Fact]
    public void ANullAfterAndNoReserveAreFine()
    {
        var kept = BlockCatalog.Check("ad-slot", Json(new Dictionary<string, object?> { ["slot"] = "top-banner", ["kind"] = "top-banner", ["after"] = null }), out _);
        kept.ShouldNotBeNull();
        kept.Value.TryGetProperty("after", out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("""{"kind":"top-banner"}""")]                                          // no slot
    [InlineData("""{"slot":"top-banner"}""")]                                          // no kind
    [InlineData("""{"slot":"Top Banner","kind":"top-banner"}""")]                      // a bad code
    [InlineData("""{"slot":"-x","kind":"top-banner"}""")]                              // starts with '-'
    [InlineData("""{"slot":"top-banner","kind":"popup"}""")]                           // an unknown kind
    [InlineData("""{"slot":"a","kind":"in-article","after":0}""")]                     // after out of range
    [InlineData("""{"slot":"a","kind":"in-article","after":51}""")]
    [InlineData("""{"slot":"a","kind":"in-article","after":"3"}""")]
    [InlineData("""{"slot":"a","kind":"top-banner","after":3}""")]                     // only in-article follows a paragraph
    [InlineData("""{"slot":"a","kind":"top-banner","reserve":{"mobile":1001}}""")]
    [InlineData("""{"slot":"a","kind":"top-banner","reserve":{"mobile":-1}}""")]
    [InlineData("""{"slot":"a","kind":"top-banner","reserve":{"tablet":10}}""")]
    [InlineData("""{"slot":"a","kind":"top-banner","amp":{"size":[320]}}""")]
    [InlineData("""{"slot":"a","kind":"top-banner","amp":{"size":[0,50]}}""")]
    [InlineData("""{"slot":"a","kind":"top-banner","script":"x"}""")]                  // an unknown key
    public void ABadAdSlotIsRefusedWithAReason(string json)
    {
        BlockCatalog.Check("ad-slot", JsonDocument.Parse(json).RootElement, out var reason).ShouldBeNull();
        reason.ShouldNotBeEmpty();
    }

    [Fact]
    public void AnAdSlotOverTwoKilobytesIsRefused()
    {
        var big = Json(new { slot = "top-banner", kind = "top-banner", amp = new { size = new[] { 320, 50 } }, pad = new string('x', 2100) });
        BlockCatalog.Check("ad-slot", big, out var reason).ShouldBeNull();
        reason.ShouldContain("2048");
        BlockCatalog.Check("ad-slot", Json(new[] { 1 }), out _).ShouldBeNull();
    }

    // ---- What the pages write ----

    [Fact]
    public async Task TheWebPageWritesTheMarkerAndNothingElse()
    {
        var page = await Bench.Renderer().CanonicalAsync(Document(),
            Design(Block("ad-slot-3", "ad-slot", Ad("in-article", "in-article", after: 4))), new RenderSettings());

        var tag = System.Text.RegularExpressions.Regex.Match(page.Html, "<div class=\"cd-ad\"[^>]*></div>").Value;
        tag.ShouldStartWith("""<div class="cd-ad" data-ad-slot="in-article" data-ad-kind="in-article" data-ad-place="ad-slot-3" data-ad-after="4" data-block-type="ad-slot" """);
        tag.ShouldNotContain("style=");
        page.Html.ShouldNotContain("<script");
    }

    [Fact]
    public async Task AMarkerWithoutAfterHasNoAfterAttribute()
    {
        var page = await Bench.Renderer().CanonicalAsync(Document(), Design(Block("ad-slot-1", "ad-slot", Ad())), new RenderSettings());

        page.Html.ShouldContain("""data-ad-slot="top-banner" data-ad-kind="top-banner" data-ad-place="ad-slot-1" data-block-type="ad-slot" """);
        page.Html.ShouldNotContain("data-ad-after");
    }

    [Fact]
    public async Task TheAmpPageLeavesTheAdSlotOutAndStaysValid()
    {
        var page = await Bench.Renderer().AmpAsync(Document(), Design(Block("ad-slot-1", "ad-slot", Ad())), new RenderSettings());

        page.AmpIssues.ShouldBeEmpty(string.Join("; ", page.AmpIssues.Select(i => i.Message)));
        page.Html.ShouldNotContain("data-ad-slot");
        page.Html.ShouldNotContain("cd-ad");
    }

    [Fact]
    public async Task ABadIdOrBadDataWritesNothing()
    {
        var renderer = Bench.Renderer();
        (await renderer.CanonicalAsync(Document(), Design(Block("x\"y", "ad-slot", Ad())), new RenderSettings())).Html.ShouldNotContain("data-ad-slot");
        (await renderer.CanonicalAsync(Document(), Design(Block("ad-slot-1", "ad-slot", Json(new { slot = "x" }))), new RenderSettings())).Html.ShouldNotContain("data-ad-slot");
    }

    [Fact]
    public async Task AnUnknownTemplateStillWritesNothing()
    {
        var page = await Bench.Renderer().CanonicalAsync(Document(), Design(Block("zzz-1", "zzz", Json(new { }))), new RenderSettings());
        page.Html.ShouldNotContain("zzz");
    }

    [Fact]
    public async Task ABlockStaysOneThingInEveryView()
    {
        var ad = Block("ad-slot-1", "ad-slot", Ad());
        var page = await Bench.Renderer().CanonicalAsync(Document(), Design(ad), new RenderSettings());

        // Mobile, Tablet and Desktop share one tree: one responsive page, one marker.
        System.Text.RegularExpressions.Regex.Matches(page.Html, "data-ad-place=\"ad-slot-1\"").Count.ShouldBe(1);
    }

    // ---- ads=none and the counts ----

    [Fact]
    public void WithoutAdsDropsTheAdsCategoryAndKeepsTheRest()
    {
        var links = Block("related-links-1", "related-links", Json(new { items = new[] { new { title = "a", permalink = "/a" } } }));
        var design = Design(Block("ad-slot-1", "ad-slot", Ad()), links);

        var without = design.Without(BlockCategories.Ads);

        without.Mobile.Placements.Select(p => p.Part).ShouldBe(["block:related-links-1"]);
        without.Amp.Placements.Select(p => p.Part).ShouldBe(["block:related-links-1"]);
        var noAds = Design(links);
        noAds.Without(BlockCategories.Ads).ShouldBeSameAs(noAds);
    }

    [Fact]
    public void TheCountsAreByKindForEachOutputAndSkipHiddenOnes()
    {
        var design = Design(Block("ad-slot-1", "ad-slot", Ad()), Block("ad-slot-2", "ad-slot", Ad("in-article", "in-article", 3)),
            Block("ad-slot-3", "ad-slot", Ad("in-article", "in-article", 5)), Block("ad-slot-4", "ad-slot", Ad("rail", "rail"), hidden: true));

        var counts = DesignAds.Counts(design, [DesignOutputs.Responsive]);

        counts[DesignOutputs.Responsive].ShouldBe(new Dictionary<string, int> { ["top-banner"] = 1, ["in-article"] = 2 });
        DesignAds.Counts(Design(), [DesignOutputs.Responsive]).ShouldBeEmpty();
    }
}
