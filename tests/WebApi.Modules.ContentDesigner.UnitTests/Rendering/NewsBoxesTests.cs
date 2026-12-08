using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using soft.square.net.ContentDesigner.Rendering;
using soft.square.net.ContentDesigner.Rendering.Amp;
using soft.square.net.ContentDesigner.Rendering.Blocks;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;
using RenderBlock = soft.square.net.ContentDesigner.Rendering.Model.RenderBlock;
using RenderDocument = soft.square.net.ContentDesigner.Rendering.Model.RenderDocument;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Rendering;

/// <summary>
/// Proposal #20's blocks (DynamicFields 1.0.0-preview.10): block.factbox is an <c>aside[data-df-box=sidebar]</c> named by
/// its title, with its facts as <c>ul[data-df-list]</c> and a source line; block.correction an
/// <c>aside[role=note][data-df-note=kind]</c> with its kind's label and a <c>&lt;time&gt;</c>. The markup is DynamicFields'
/// (the same on the web and AMP pages); the look is NewsBoxes.Web (web, theme tokens) and AmpStyles (AMP). The article's
/// JSON-LD carries <c>correction</c> for a correction or a clarification, never for an update (DynamicFields' PageJsonLd).
/// Golden files: Golden/news-boxes.{web|amp}.{en|ar}.html hold the page's body (<c>UPDATE_GOLDEN=1</c> rewrites them).
/// </summary>
public class NewsBoxesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static RenderDocument Document(string culture)
    {
        var ar = culture == "ar";
        return new("post.news", culture, ar ? "يوم الميزانية" : "Budget day", Json(new { headline = "Budget day" }),
        [
            new RenderBlock("f1", "n-f1", "block.factbox", 1,
                Json(new
                {
                    title = ar ? "حقائق سريعة" : "Key facts",
                    items = ar ? new[] { "تأسست: 1952", "الموظفون: 40,000" } : ["Founded: 1952", "Staff: 40,000"],
                    source = ar ? "التقرير السنوي" : "Annual report"
                }),
                Json(new { tone = "muted" })),
            new RenderBlock("c1", "n-c1", "block.correction", 1,
                Json(new { kind = "correction", text = ar ? "صُحّح اسم الوزير." : "The minister's name was corrected.", date = "2026-12-01" }), Json(new { })),
            new RenderBlock("c2", "n-c2", "block.correction", 1,
                Json(new { kind = "update", text = ar ? "أُضيفت أرقام جديدة." : "New figures were added.", date = "2026-12-02" }), Json(new { })),
            new RenderBlock("c3", "n-c3", "block.correction", 1,
                Json(new { kind = "clarification", text = ar ? "وُضّح مصدر الرقم." : "The figure's source was made clear.", date = "2026-12-03" }), Json(new { }))
        ], RenderDocument.DirectionOf(culture), CanonicalUrl: $"https://news.example/{culture}/news/budget-day");
    }

    private static RenderDesign Design()
    {
        var view = new RenderView([new RenderRegion("main", "Section")],
            [new RenderPlacement("content:f1", "main", 0), new RenderPlacement("content:c1", "main", 1),
             new RenderPlacement("content:c2", "main", 2), new RenderPlacement("content:c3", "main", 3)]);
        return new RenderDesign(view, view, view, view);
    }

    private static Task<RenderedPage> Render(bool amp, string culture) => amp
        ? Bench.Renderer().AmpAsync(Document(culture), Design(), new RenderSettings())
        : Bench.Renderer().CanonicalAsync(Document(culture), Design(), new RenderSettings());

    [Theory]
    [InlineData(false, "en")]
    [InlineData(false, "ar")]
    [InlineData(true, "en")]
    [InlineData(true, "ar")]
    public async Task TheBodyMatchesItsGoldenFile(bool amp, string culture) =>
        DesignedBodyTests.Golden($"news-boxes.{(amp ? "amp" : "web")}.{culture}", DesignedBodyTests.BodyOf((await Render(amp, culture)).Html));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheMarkupIsDynamicFieldsBoxes(bool amp)
    {
        var html = (await Render(amp, "en")).Html;

        html.ShouldContain("<aside data-mb-tone=\"muted\" data-mb-block=\"block.factbox\" data-df-box=\"sidebar\" aria-label=\"Key facts\">");
        html.ShouldContain("<h2>Key facts</h2>");
        html.ShouldContain("<ul data-df-list=\"\"><li>Founded: 1952</li><li>Staff: 40,000</li></ul>");
        html.ShouldContain("<p data-df-source=\"\"><span>Source:</span> Annual report</p>");
        foreach (var kind in new[] { "correction", "update", "clarification" })
            html.ShouldContain($"data-df-box=\"note\" role=\"note\" data-df-note=\"{kind}\"");
        html.ShouldContain("<span data-df-note-label>Correction</span>");
        html.ShouldContain("<time datetime=\"2026-12-01\">");
        // Only the studio's canvas marks them as cards.
        html.ShouldNotContain("data-df-preview-card");
    }

    [Fact]
    public async Task TheArabicPageHasArabicLabelsAndMirrors()
    {
        var html = System.Net.WebUtility.HtmlDecode((await Render(false, "ar")).Html);

        html.ShouldStartWith("<!doctype html><html lang=\"ar\" dir=\"rtl\">");
        html.ShouldContain("<span>المصدر:</span>");
        html.ShouldContain("<span data-df-note-label>تصحيح</span>");
        html.ShouldContain("<span data-df-note-label>تحديث</span>");
        html.ShouldContain("<span data-df-note-label>توضيح</span>");
    }

    [Fact]
    public async Task TheWebPageCarriesTheBoxesLookOnceAndOnlyWhenItHasABox()
    {
        var html = (await Render(false, "en")).Html;
        Regex.Matches(html, Regex.Escape(NewsBoxes.Web)).Count.ShouldBe(1);

        var plain = new RenderDocument("post.news", "en", "Plain", Json(new { headline = "Plain" }),
            [new RenderBlock("f1", "n-f1", "block.paragraph", 1, Json(new { text = "Words" }), Json(new { }))], "ltr");
        (await Bench.Renderer().CanonicalAsync(plain, Design(), new RenderSettings())).Html.ShouldNotContain(NewsBoxes.Web);
    }

    [Fact]
    public void TheWebLookUsesThemeTokensLogicalPropertiesAndADistinctAccentPerKind()
    {
        var css = NewsBoxes.Web;

        Regex.IsMatch(css, "#[0-9a-fA-F]{3,8}\\b").ShouldBeFalse(css); // tokens only: they follow the light and dark themes
        css.ShouldContain("var(--mud-palette-");
        foreach (var physical in new[] { "margin-left", "margin-right", "padding-left", "padding-right", "border-left", "border-right", "float:left", "float:right" })
            css.ShouldNotContain(physical);
        css.ShouldContain("border-inline-start:4px solid var(--cd-note-accent)");
        var accents = NewsBoxes.Kinds.Select(k => Regex.Match(css, $"\\[data-df-note={k}\\]\\{{--cd-note-accent:([^}}]+)\\}}").Groups[1].Value).ToList();
        accents.ShouldAllBe(a => a.Length > 0);
        accents.Distinct().Count().ShouldBe(3);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ar")]
    public async Task TheAmpPagePassesTheChecksAndStaysWithinTheCssBudget(string culture)
    {
        var page = await Render(true, culture);

        page.AmpIssues.ShouldBeEmpty(string.Join("; ", page.AmpIssues.Select(i => $"{i.Rule}: {i.Message}")));
        page.CssBytes.ShouldBeLessThan(AmpStyles.MaxBytes);
        AmpStyles.Css.ShouldContain("[data-df-box=sidebar]");
        AmpStyles.Css.ShouldContain("[data-df-list]");
        foreach (var kind in NewsBoxes.Kinds) AmpStyles.Css.ShouldContain($"[data-df-note={kind}]");
        AmpStyles.Css.ShouldContain("border-inline-start");
    }

    [Fact]
    public async Task AnUnknownKindIsAPlainNoteAndAnEmptyBoxIsLeftOut()
    {
        var document = new RenderDocument("post.news", "en", "Odd", Json(new { headline = "Odd" }),
        [
            new RenderBlock("f1", "n-f1", "block.factbox", 1, Json(new { }), Json(new { })),
            new RenderBlock("c1", "n-c1", "block.correction", 1, Json(new { kind = "<script>", text = "Odd" }), Json(new { }))
        ], "ltr");
        var view = new RenderView([new RenderRegion("main", "Section")], [new RenderPlacement("content:f1", "main", 0), new RenderPlacement("content:c1", "main", 1)]);

        var html = (await Bench.Renderer().CanonicalAsync(document, new RenderDesign(view, view, view, view), new RenderSettings())).Html;

        html.ShouldNotContain("data-df-box=\"sidebar\"");
        html.ShouldContain("data-df-note=\"note\"");
        html.ShouldContain("<span data-df-note-label>Note</span>");
        html.ShouldNotContain("<script>");
    }

    [Fact]
    public async Task TheStudioCardIsDynamicFieldsPreviewBox()
    {
        var document = Document("en");
        var page = new PageModel(document, [], false);
        var html = await RenderComponentAsync<CorrectionBlock>(new BlockContext(Node(document.Contents[1]), document, new RenderSettings(), false, page));
        html.ShouldContain("data-df-preview-card");
        html.ShouldContain("data-df-note=\"correction\"");
        var box = await RenderComponentAsync<FactboxBlock>(new BlockContext(Node(document.Contents[0]), document, new RenderSettings(), false, page));
        box.ShouldContain("data-df-box=\"sidebar\" aria-label=\"Key facts\" data-df-preview-card");
    }

    private static BlockNode Node(RenderBlock block) => new(block, new Dictionary<string, object> { ["data-mb-block"] = block.FieldKey }, [],
        new Dictionary<string, IReadOnlyDictionary<string, object>>(), new HashSet<string>());

    private static async Task<string> RenderComponentAsync<T>(BlockContext context) where T : Microsoft.AspNetCore.Components.IComponent
    {
        var services = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(new Microsoft.Extensions.DependencyInjection.ServiceCollection());
        await using var renderer = new Microsoft.AspNetCore.Components.Web.HtmlRenderer(services, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        return await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync<T>(
            Microsoft.AspNetCore.Components.ParameterView.FromDictionary(new Dictionary<string, object?> { ["Context"] = context, ["Preview"] = true }))).ToHtmlString());
    }

    // ───────────── JSON-LD ─────────────

    private const string CorrectedJson = """
    {
      "schemaId": "post.news", "schemaVersion": 2,
      "content": { "headline": "Budget day", "description": "The budget.", "author": "Mona", "datePublished": "2026-11-20T09:00:00Z" },
      "style": {},
      "children": [
        { "nodeId": "n-f1", "schemaId": "block.factbox", "schemaVersion": 1, "content": { "title": "Key facts", "items": ["Founded: 1952"] }, "style": {}, "children": [] },
        { "nodeId": "n-c1", "schemaId": "block.correction", "schemaVersion": 1,
          "content": { "kind": "correction", "text": "The minister's name was corrected.", "date": "2026-12-01" }, "style": {}, "children": [] },
        { "nodeId": "n-c2", "schemaId": "block.correction", "schemaVersion": 1,
          "content": { "kind": "update", "text": "New figures were added.", "date": "2026-12-02" }, "style": {}, "children": [] },
        { "nodeId": "n-c3", "schemaId": "block.correction", "schemaVersion": 1,
          "content": { "kind": "clarification", "text": "The figure's source was made clear.", "date": "2026-12-03" }, "style": {}, "children": [] }
      ]
    }
    """;

    private static readonly RenderField NewsField = new("post.news", 2, "News", "NewsArticle",
    [
        new RenderProperty("headline", "Headline", PropertyKind.Text, SchemaProperty: "headline"),
        new RenderProperty("description", "Summary", PropertyKind.Text, SchemaProperty: "description"),
        new RenderProperty("author", "Author", PropertyKind.Text, SchemaProperty: "author"),
        new RenderProperty("datePublished", "Published", PropertyKind.DateTime, SchemaProperty: "datePublished")
    ], CanBeRoot: true, UrlPrefix: "news");

    private static readonly RenderField FactboxField = new("block.factbox", 1, "Factbox", NewsBoxes.SideBarType,
    [
        new RenderProperty("title", "Title", PropertyKind.Text, SchemaProperty: "name"),
        new RenderProperty("items", "Facts", PropertyKind.Text),
        new RenderProperty("source", "Source", PropertyKind.Text)
    ]);

    private static readonly RenderField CorrectionField = new("block.correction", 1, "Correction", NewsBoxes.CorrectionType,
    [
        new RenderProperty("kind", "Kind", PropertyKind.Choice),
        new RenderProperty("text", "Text", PropertyKind.Text, SchemaProperty: "text"),
        new RenderProperty("date", "Date", PropertyKind.Date, SchemaProperty: "datePublished")
    ]);

    private static async Task<JsonObject> PublishedJsonLd()
    {
        var fields = Bench.Fields();
        fields.GetRenderFieldAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.ArgAt<string>(0) switch
            {
                "post.news" => NewsField,
                "block.factbox" => FactboxField,
                "block.correction" => CorrectionField,
                _ => null
            }));
        var post = new PublishedPost(7, "pub-7", Samples.Permalink, "Budget day", new DateTimeOffset(2026, 11, 20, 9, 0, 0, TimeSpan.Zero),
            "post.news", 2, JsonDocument.Parse(CorrectedJson).RootElement.Clone(), [], "post.news", "/en/news/budget-day")
        {
            OriginalLanguage = "en",
            Addresses = [("en", "/en/news/budget-day")]
        };
        var design = new PublishedDesign(1, Samples.Design(), 2, new Dictionary<string, int>(), new Dictionary<string, string>(), "editor", DateTimeOffset.UnixEpoch);
        var page = await Bench.Workbench(fields, options: new ContentDesignerOptions { SiteBaseUrl = "https://news.example", SiteName = "Example News" })
            .RenderPublishedAsync(design, post, false, "en", Ct, new Dictionary<string, RenderPostList>());
        var script = Regex.Match(page.Html, "<script type=\"application/ld\\+json\">(.*?)</script>", RegexOptions.Singleline);
        script.Success.ShouldBeTrue(page.Html);
        return JsonNode.Parse(script.Groups[1].Value)!.AsObject();
    }

    [Fact]
    public async Task ThePublishedPagesJsonLdCarriesTheCorrectionsButNotTheUpdate()
    {
        var ld = await PublishedJsonLd();
        var article = ld["@graph"] is JsonArray graph ? graph.OfType<JsonObject>().First(n => n["@type"]?.ToString() == "NewsArticle") : ld;

        var corrections = article["correction"] switch
        {
            JsonArray list => list.OfType<JsonObject>().ToList(),
            JsonObject one => [one],
            _ => []
        };
        corrections.Select(c => c["@type"]!.ToString()).ShouldBe(["CorrectionComment", "CorrectionComment"]);
        corrections.Select(c => c["text"]!.ToString()).ShouldBe(["The minister's name was corrected.", "The figure's source was made clear."]);
        corrections.Select(c => c["datePublished"]!.ToString()).ShouldBe(["2026-12-01", "2026-12-03"]);
        article.ToJsonString().ShouldNotContain("New figures were added.");
    }
}
