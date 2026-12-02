using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary>Where a post's pages are public: the site's addresses, the settings' placeholders, the tenant.</summary>
public class PublicAddressesTests
{
    private const string Site = "https://news.example";
    private const string Api = "/api/content/public/pub-7";
    private const string Render = "/api/contentdesigner/render/pub-7/amp";

    private static PageAddresses Of(string site, string? path, string template = ContentDesignerOptions.DefaultAmpUrlTemplate) =>
        PublicAddresses.Of(site, template, "pub-7", Api, path);

    [Theory]
    [InlineData(Site, "/news/final-day")]
    [InlineData(Site + "/", "/news/final-day")]
    public void WithASiteThePagesAreTheSites(string site, string path)
    {
        var addresses = Of(site, path);
        addresses.Canonical.ShouldBe("https://news.example/news/final-day");
        addresses.Amp.ShouldBe("https://news.example/amp/pub-7/final-day");
    }

    [Fact]
    public void TheSlugIsTheLastSegmentAsItIsInTheCanonicalLink()
    {
        var addresses = Of(Site, "/news/sport/اليوم-الأخير");
        addresses.Canonical.ShouldBe("https://news.example/news/sport/اليوم-الأخير");
        addresses.Amp.ShouldBe("https://news.example/amp/pub-7/اليوم-الأخير");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("/news/final-day")]
    public void WithoutASiteAddressNothingChanges(string? path)
    {
        var addresses = Of("", path);
        addresses.Canonical.ShouldBe("/" + Api.TrimStart('/'));
        addresses.Amp.ShouldBe(Render);
        DesignWorkbench.JsonLdUrl(addresses).ShouldBeNull();
    }

    [Fact]
    public void APostWithNoSitePathKeepsTheAddressesItHadBefore()
    {
        var addresses = Of(Site, null);
        addresses.Canonical.ShouldBe(Site + Api);
        addresses.Amp.ShouldBe(Render);
    }

    [Theory]
    [InlineData("//evil.example/x")]
    [InlineData("https://evil.example/x")]
    [InlineData("news/final-day")]
    [InlineData("/news/")]
    [InlineData("/")]
    [InlineData("/news/a b")]
    [InlineData("/news/a?x=1")]
    [InlineData("/news/a#x")]
    [InlineData("/\\evil.example")]
    public void APathThatIsNotOneOnTheSiteIsNotUsed(string path) =>
        Of(Site, path).ShouldBe(new PageAddresses(Site + Api, Render));

    [Fact]
    public void AnOwnAmpTemplateIsUsedAsWritten()
    {
        Of(Site, "/news/final-day", "https://amp.example/{publicId}/{slug}.html").Amp.ShouldBe("https://amp.example/pub-7/final-day.html");
        Of("", "/news/final-day", "https://amp.example/{publicId}").Amp.ShouldBe("https://amp.example/pub-7");
        // It needs a slug the post has not: a broken address would be worse than the render route.
        Of(Site, null, "https://amp.example/{slug}").Amp.ShouldBe(Render);
    }

    [Fact]
    public void TheTenantInASettingIsTheServersEscaped()
    {
        PublicAddresses.ForTenant("https://{tenant}.news.example/t/{tenant}", Bench.Tenant("a b/c?d"))
            .ShouldBe("https://a%20b%2Fc%3Fd.news.example/t/a%20b%2Fc%3Fd");
        PublicAddresses.ForTenant(Site, Substitute.For<ITenantContext>()).ShouldBe(Site); // no placeholder: no tenant needed
    }

    [Theory]
    [InlineData("ar", "/news/اليوم")]
    [InlineData("ar-EG", "/news/اليوم")] // the parent culture's slug
    [InlineData("EN", "/news/final-day")]
    [InlineData("fr", "/news/اليوم")] // the first culture (ordinal), as Content picks
    [InlineData(null, "/news/اليوم")]
    public void ADraftsPathIsTheOneContentWillGiveIt(string? culture, string expected)
    {
        var post = Samples.Post() with { Slugs = new Dictionary<string, string> { ["en"] = "final-day", ["ar"] = "اليوم" } };
        PublicAddresses.SitePathOf(post, culture).ShouldBe(expected);
    }

    [Fact]
    public void ThePathContentPlansWinsSuchAsADatedNewsAddress()
    {
        var slugs = new Dictionary<string, string> { ["en"] = "final-day", ["ar"] = "اليوم" };
        var dated = Samples.Post() with { Slugs = slugs, PlannedPaths = new Dictionary<string, string> { ["und"] = "/news/2026/12/02/pub-7" } };
        PublicAddresses.SitePathOf(dated, "ar-EG").ShouldBe("/news/2026/12/02/pub-7"); // one address for every language
        PublicAddresses.SitePathOf(dated, null).ShouldBe("/news/2026/12/02/pub-7");

        var perLanguage = Samples.Post() with
        {
            Slugs = slugs,
            PlannedPaths = new Dictionary<string, string> { ["ar"] = "/articles/2026/اليوم", ["en"] = "/articles/2026/final-day" }
        };
        PublicAddresses.SitePathOf(perLanguage, "en-GB").ShouldBe("/articles/2026/final-day");
        PublicAddresses.SitePathOf(perLanguage, "fr").ShouldBe("/articles/2026/اليوم"); // the first, as Content picks
    }

    [Fact]
    public void ADraftWithoutSlugsUsesItsPublicIdAndWithoutAPrefixTheLivePath()
    {
        PublicAddresses.SitePathOf(Samples.Post() with { Slugs = null }, "en").ShouldBe("/news/pub-7");
        PublicAddresses.SitePathOf(Samples.Post() with { UrlPrefix = null, CanonicalPath = "/old/path" }, "en").ShouldBe("/old/path");
        PublicAddresses.SitePathOf(Samples.Post() with { UrlPrefix = null }, "en").ShouldBeNull();
    }

    /// <summary>The settings of a deployment with a host per tenant, and what a published post's pages then say.</summary>
    private static ContentDesignerOptions PerTenant => new()
    {
        SiteBaseUrl = "https://{tenant}.news.example",
        AmpUrlTemplate = "https://amp.news.example/{tenant}/{publicId}/{slug}",
        AssetUrlTemplate = "/api/storage/public/{tenant}/{id}/file"
    };

    [Fact]
    public async Task APublishedPageNamesTheServersTenantInItsAddressesAssetsAndJsonLd()
    {
        var fields = Bench.Fields();
        string? jsonLdUrl = null;
        IReadOnlyDictionary<string, RenderAsset>? assets = null;
        fields.BuildJsonLdAsync(default!, default, default, default, default, TestContext.Current.CancellationToken).ReturnsForAnyArgs(call =>
        {
            jsonLdUrl = call.ArgAt<string?>(1);
            assets = call.ArgAt<IReadOnlyDictionary<string, RenderAsset>?>(3);
            return Task.FromResult<JsonLdResult?>(new JsonLdResult(Bench.JsonLd, []));
        });
        var workbench = Bench.Workbench(fields, options: PerTenant, tenant: Bench.Tenant("globex"));
        // Content's data is never a template: a "{tenant}" in it stays as it is.
        var document = System.Text.Json.JsonDocument.Parse(Samples.Document.GetRawText()
            .Replace("\"headline\": \"Final day at the venue\"", "\"headline\": \"A {tenant} story\"")).RootElement.Clone();
        var post = new PublishedPost(7, "pub-7", Samples.Permalink, "A {tenant} story", TestClock.Start, "post.news", 2,
            document, ["en"], CanonicalPath: Samples.SitePath);
        var design = new PublishedDesign(1, Samples.Design(), 2,
            Samples.Post().Contents.ToDictionary(c => c.ContentId, c => c.Revision),
            Samples.Post().Contents.ToDictionary(c => c.ContentId, c => c.NodeId), "desk", TestClock.Start);

        var web = await workbench.RenderPublishedAsync(design, post, amp: false, "en", TestContext.Current.CancellationToken);

        web.Html.ShouldContain("<link rel=\"canonical\" href=\"https://globex.news.example/news/final-day\">");
        web.Html.ShouldContain("<link rel=\"amphtml\" href=\"https://amp.news.example/globex/pub-7/final-day\">");
        web.Html.ShouldContain("/api/storage/public/globex/");
        web.Html.ShouldContain("A {tenant} story");
        web.Html.ShouldNotContain("/api/storage/items/");
        jsonLdUrl.ShouldBe("https://globex.news.example/news/final-day");
        assets.ShouldNotBeNull().Values.ShouldAllBe(a => a.Url.StartsWith("https://globex.news.example/api/storage/public/globex/"));
        assets.ShouldNotBeEmpty();
        // The server never resolves assets any other way: the studio's short-lived links cannot reach published output.
        workbench.Settings.Resolve.ShouldBeNull();
    }
}
