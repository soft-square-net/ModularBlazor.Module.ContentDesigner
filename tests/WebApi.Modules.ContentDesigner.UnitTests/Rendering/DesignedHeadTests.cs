using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.DynamicFields.Rendering.Head;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Rendering;

/// <summary>
/// A designed page's head is DynamicFields' <c>PageHead</c>, as on Content's pages (browser test P1): Open Graph, X,
/// hreflang for the live languages, the JSON-LD with its publisher, the kind's search and sharing defaults, and the
/// page in the language its values are in. Golden files: Golden/designed-head.{web|amp}.html hold the page's head
/// (<c>UPDATE_GOLDEN=1</c> rewrites them).
/// </summary>
public class DesignedHeadTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ContentDesignerOptions Options => new() { SiteBaseUrl = "https://news.example", SiteName = "Example News" };

    /// <summary>The news kind as DynamicFields' renderer reads it, with a default share title.</summary>
    private static RenderField NewsField { get; } = new("post.news", 2, "News", "NewsArticle",
    [
        new RenderProperty("headline", "Headline", PropertyKind.Text, SchemaProperty: "headline"),
        new RenderProperty("description", "Summary", PropertyKind.Text, SchemaProperty: "description"),
        new RenderProperty("image", "Main image", PropertyKind.Asset, SchemaProperty: "image"),
        new RenderProperty("author", "Author", PropertyKind.Text, SchemaProperty: "author"),
        new RenderProperty("datePublished", "Published", PropertyKind.DateTime, SchemaProperty: "datePublished")
    ], CanBeRoot: true, UrlPrefix: "news", SeoDefaults: new SeoDefaults(ShareTitle: "{headline} | {site}"));

    private static IFieldsApi Fields(bool answers = true)
    {
        var fields = Bench.Fields();
        fields.GetRenderFieldAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(answers && call.ArgAt<string>(0) == "post.news" ? NewsField : null));
        return fields;
    }

    /// <summary>Written in English, live in Arabic too; the reader asked for <paramref name="culture"/>.</summary>
    private static PublishedPost Post(string culture) => new(7, "pub-7", Samples.Permalink, "Final day at the venue",
        new DateTimeOffset(2026, 11, 20, 9, 0, 0, TimeSpan.Zero), "post.news", 2, Samples.Document,
        culture == "ar" ? ["ar"] : [], "post.news", culture == "ar" ? "/ar/news/final-day" : "/en/news/final-day")
    {
        OriginalLanguage = "en",
        Languages = ["ar"],
        Addresses = [("en", "/en/news/final-day"), ("ar", "/ar/news/final-day"), ("fr", "/fr/news/final-day")]
    };

    private static PublishedDesign Design() => new(1, Samples.Design(), 2, new Dictionary<string, int>(),
        Samples.Post().Contents.ToDictionary(c => c.ContentId, c => c.NodeId), "editor", DateTimeOffset.UnixEpoch);

    private static async Task<string> Render(bool amp, string culture = "en", bool answers = true) =>
        (await RenderPageAsync(amp, culture, answers)).Html;

    /// <summary>The published page, for <see cref="AmpPagesTests"/> too.</summary>
    internal static Task<soft.square.net.ContentDesigner.Rendering.RenderedPage> RenderPageAsync(bool amp, string culture = "en", bool answers = true) =>
        Bench.Workbench(Fields(answers), options: Options)
            .RenderPublishedAsync(Design(), Post(culture), amp, culture, Ct, new Dictionary<string, soft.square.net.ContentDesigner.Rendering.Model.RenderPostList>());

    /// <summary>The page's head, the AMP page's custom CSS left out (AmpStyles has its own tests).</summary>
    private static string Head(string html) => System.Text.RegularExpressions.Regex.Replace(
        DesignedBodyTests.Lines(html[html.IndexOf("<head>", StringComparison.Ordinal)..(html.IndexOf("</head>", StringComparison.Ordinal) + "</head>".Length)]),
        "<style amp-custom>[^<]*</style>", "<style amp-custom>…</style>");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheHeadMatchesItsGoldenFile(bool amp) =>
        DesignedBodyTests.Golden($"designed-head.{(amp ? "amp" : "web")}", Head(await Render(amp)));

    [Fact]
    public async Task TheWebPageHasSocialCardsHreflangAndThePublisher()
    {
        var html = await Render(amp: false);

        html.ShouldContain("<meta property=\"og:title\" content=\"Final day at the venue | Example News\">"); // the kind's default
        html.ShouldContain("<meta property=\"og:description\" content=\"The last day, in pictures.\">");
        html.ShouldContain("<meta property=\"og:url\" content=\"https://news.example/en/news/final-day\">");
        html.ShouldContain("<meta property=\"og:site_name\" content=\"Example News\">");
        html.ShouldContain("<meta property=\"og:locale\" content=\"en\">");
        html.ShouldContain("<meta property=\"og:locale:alternate\" content=\"ar\">");
        html.ShouldContain("<meta property=\"og:image\" content=\"https://news.example/api/storage/items/asset-hero/content\">");
        html.ShouldContain("<meta name=\"twitter:card\" content=\"summary_large_image\">");
        // hreflang: the post's own language and its live translation, not a path without a translation.
        html.ShouldContain("<link rel=\"alternate\" hreflang=\"ar\" href=\"https://news.example/ar/news/final-day\">");
        html.ShouldContain("<link rel=\"alternate\" hreflang=\"en\" href=\"https://news.example/en/news/final-day\">");
        html.ShouldContain("<link rel=\"alternate\" hreflang=\"x-default\" href=\"https://news.example/en/news/final-day\">");
        html.ShouldNotContain("hreflang=\"fr\"");
        html.ShouldContain("<link rel=\"amphtml\"");
        html.ShouldContain("\"publisher\"");
        html.ShouldContain("max-image-preview:large");
        // One head: no second title or canonical from the old head.
        html.Split("<title>").Length.ShouldBe(2);
        html.Split("rel=\"canonical\"").Length.ShouldBe(2);
    }

    [Fact]
    public async Task TheAmpPageLinksTheWebPageAndPassesTheChecks()
    {
        var page = await Bench.Workbench(Fields(), options: Options)
            .RenderPublishedAsync(Design(), Post("en"), true, "en", Ct, new Dictionary<string, soft.square.net.ContentDesigner.Rendering.Model.RenderPostList>());

        page.Html.ShouldContain("<link rel=\"canonical\" href=\"https://news.example/en/news/final-day\">");
        page.Html.ShouldNotContain("rel=\"amphtml\"");
        page.Html.ShouldContain("<meta property=\"og:title\"");
        page.AmpIssues.ShouldBeEmpty(string.Join("; ", page.AmpIssues.Select(i => i.Message)));
    }

    /// <summary>The page says the language its values are in: a reader of /ar/ gets the Arabic translation's page.</summary>
    [Fact]
    public async Task ThePageIsInTheLanguageOfItsValues()
    {
        (await Render(amp: false, culture: "ar")).ShouldStartWith("<!doctype html><html lang=\"ar\" dir=\"rtl\">");
        (await Render(amp: false, culture: "en")).ShouldStartWith("<!doctype html><html lang=\"en\" dir=\"ltr\">");
    }

    /// <summary>Without DynamicFields' field (an anonymous caller without the service client), the minimal head stays.</summary>
    [Fact]
    public async Task WithoutTheFieldThePageKeepsTheMinimalHead()
    {
        var html = await Render(amp: false, answers: false);

        html.ShouldContain("<title>Final day at the venue</title>");
        html.ShouldContain("<script type=\"application/ld+json\">");
        html.ShouldNotContain("og:title");
    }
}
