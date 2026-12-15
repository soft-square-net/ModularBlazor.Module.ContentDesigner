using Microsoft.AspNetCore.Components;
using soft.square.net.ContentDesigner.Rendering;
using soft.square.net.ContentDesigner.Rendering.Model;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Rendering;

/// <summary>The <c>widget-area</c> template (Widgets W3 contract, sections 1 and 4): its data check, and the marker it writes on web and AMP.</summary>
public class WidgetAreaBlockTests
{
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static JsonElement Area(string area) => Json(new { area });

    private static RenderDocument Document() =>
        new("post.news", "ar", "Front", Json(new { }), [], RenderDocument.DirectionOf("ar"), CanonicalUrl: "https://news.example/news/front");

    private static RenderDesign Design(params RenderPlacement[] placements)
    {
        var view = new RenderView([new RenderRegion("main", "Section")], placements);
        return new RenderDesign(view, view, view, view);
    }

    private static RenderPlacement Block(string id, JsonElement data) =>
        new($"block:{id}", "main", 0, false, Block: new RenderBlockPart("widget-area", data));

    [Fact]
    public void TheTemplateIsRegisteredWithItsPermissionAndAnAmpComponent()
    {
        var template = BlockCatalog.Find("widget-area")!;
        template.RequiredPermission.ShouldBe("widgets.place");
        template.AmpComponent.ShouldNotBeNull();
        template.Category.ShouldBe(BlockCategories.Widgets);
        BlockCatalog.RequiredPermission("widget-area").ShouldBe("widgets.place");
        BlockCatalog.Templates.ShouldContain("widget-area");
        BlockCatalog.Starter("widget-area")!.Value.GetProperty("area").GetString().ShouldBe("post.sidebar");
    }

    [Theory]
    [InlineData("post.sidebar")]
    [InlineData("post.after-body")]
    public void BothPostAreasPass(string area)
    {
        var kept = BlockCatalog.Check("widget-area", Area(area), out var reason);
        reason.ShouldBe("");
        kept!.Value.GetProperty("area").GetString().ShouldBe(area);
    }

    [Theory]
    [InlineData("home.sidebar")]
    [InlineData("section.sidebar")]
    [InlineData("")]
    [InlineData("Post.Sidebar")]
    public void AnyOtherAreaIsRefusedWithAReason(string area)
    {
        BlockCatalog.Check("widget-area", Area(area), out var reason).ShouldBeNull();
        reason.ShouldContain("post.sidebar");
    }

    [Fact]
    public void MissingNonStringAndExtraDataAreRefused()
    {
        BlockCatalog.Check("widget-area", Json(new { }), out _).ShouldBeNull();
        BlockCatalog.Check("widget-area", Json(new { area = 3 }), out _).ShouldBeNull();
        BlockCatalog.Check("widget-area", Json(new { area = "post.sidebar", style = "x" }), out var reason).ShouldBeNull();
        reason.ShouldContain("style");
        BlockCatalog.Check("widget-area", Json(new[] { "post.sidebar" }), out _).ShouldBeNull();
    }

    [Fact]
    public async Task TheWebPageWritesExactlyTheMarkerForEachArea()
    {
        var renderer = Bench.Renderer();
        var sidebar = await renderer.CanonicalAsync(Document(), Design(Block("widget-area-1", Area("post.sidebar"))), new RenderSettings());
        sidebar.Html.ShouldContain("<div class=\"mud-widget-area\" data-widget-area=\"post.sidebar\"></div>");
        sidebar.Html.ShouldNotContain("post.after-body");

        var after = await renderer.CanonicalAsync(Document(), Design(Block("widget-area-2", Area("post.after-body"))), new RenderSettings());
        after.Html.ShouldContain("<div class=\"mud-widget-area\" data-widget-area=\"post.after-body\"></div>");
    }

    [Fact]
    public async Task TheAmpPageWritesTheMarkerForAfterBodyOnly()
    {
        var renderer = Bench.Renderer();
        var after = await renderer.AmpAsync(Document(), Design(Block("widget-area-1", Area("post.after-body"))), new RenderSettings());
        after.Html.ShouldContain("<div class=\"mud-widget-area\" data-widget-area=\"post.after-body\"></div>");
        after.AmpIssues.ShouldBeEmpty(string.Join("; ", after.AmpIssues.Select(i => i.Message)));

        var sidebar = await renderer.AmpAsync(Document(), Design(Block("widget-area-2", Area("post.sidebar"))), new RenderSettings());
        sidebar.Html.ShouldNotContain("mud-widget-area");
        sidebar.Html.ShouldNotContain("data-widget-area");
        sidebar.AmpIssues.ShouldBeEmpty(string.Join("; ", sidebar.AmpIssues.Select(i => i.Message)));
    }

    [Fact]
    public async Task ABadAreaInASavedDesignWritesNothingOnWebAndAmp()
    {
        var renderer = Bench.Renderer();
        var bad = Design(Block("widget-area-1", Area("home.sidebar")));
        (await renderer.CanonicalAsync(Document(), bad, new RenderSettings())).Html.ShouldNotContain("data-widget-area");
        (await renderer.AmpAsync(Document(), bad, new RenderSettings())).Html.ShouldNotContain("data-widget-area");
    }

    [Fact]
    public void WithoutAdsKeepsTheWidgetArea()
    {
        var design = Design(Block("widget-area-1", Area("post.sidebar")));
        design.Without(BlockCategories.Ads).ShouldBeSameAs(design);
    }
}
