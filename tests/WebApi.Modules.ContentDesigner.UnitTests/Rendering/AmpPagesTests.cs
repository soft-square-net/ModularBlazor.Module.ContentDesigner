using soft.square.net.ContentDesigner.Rendering;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Rendering;

/// <summary>
/// The AMP pages the official validator checks in CI: representative designed pages, in English and in Arabic
/// (right to left), with every block the AMP renderer has (heading, text, paragraph, quote, image, gallery, a video file
/// and a player, audio, embeds of X, YouTube, Instagram and Facebook, a section, the body, a post list, a related-links block, a factbox and correction notes, a block without a renderer), root values
/// of every kind, withdrawn files, the tenant's brand, and the published page's head (DynamicFields' PageHead).
/// Each test checks the page with <c>AmpChecker</c>; with <c>CONTENTDESIGNER_AMP_PAGES</c> set to a folder it also writes
/// the page there as <c>{name}.html</c>, for <c>tools/amp-validator</c> (the official validator) to check every file.
/// </summary>
public class AmpPagesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> Names => [.. Pages.Keys];

    [Theory]
    [MemberData(nameof(Names))]
    public async Task ThePagePassesTheAmpChecks(string name)
    {
        var page = await Pages[name]();

        page.Amp.ShouldBeTrue();
        page.AmpIssues.ShouldBeEmpty(string.Join("; ", page.AmpIssues.Select(i => $"{i.Rule}: {i.Message}")));
        if (Environment.GetEnvironmentVariable("CONTENTDESIGNER_AMP_PAGES") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
            await File.WriteAllTextAsync(Path.Combine(folder, name + ".html"), page.Html, Ct);
        }
    }

    [Fact]
    public async Task TheEveryBlockPagesUseEveryAmpComponent()
    {
        foreach (var name in new[] { "every-block.en", "every-block.ar" })
        {
            var html = (await Pages[name]()).Html;
            foreach (var element in new[] { "<amp-img", "<amp-carousel", "<amp-iframe", "<amp-video", "<amp-audio", "<amp-layout", "<blockquote",
                         "<amp-twitter", "<amp-youtube", "<amp-instagram", "<amp-facebook",
                         "data-mb-block=\"block.section\"", "data-df-box=\"sidebar\"", "<ul data-df-list",
                         "data-df-note=\"correction\"", "data-df-note=\"update\"", "data-df-note=\"clarification\"", "data-mb-block=\"block.posts\"", "data-mb-template=\"related-links\"", "data-cd-withdrawn=\"image\"" })
                html.ShouldContain(element, customMessage: $"{name} lacks {element}");
        }
        (await Pages["every-block.ar"]()).Html.ShouldStartWith("<!doctype html><html amp lang=\"ar\" dir=\"rtl\">");
    }

    private static readonly Dictionary<string, Func<Task<RenderedPage>>> Pages = new(StringComparer.Ordinal)
    {
        // The workbench's sample post (heading, paragraph, image, gallery, YouTube) and its draft page in Arabic.
        ["sample.en"] = () => Bench.Workbench().RenderDraftAsync(Samples.Design(), Samples.Post(), amp: true, null, Ct),
        ["sample.ar"] = () => Bench.Workbench().RenderDraftAsync(Samples.Design(), Samples.Post(), amp: true, "ar", Ct),
        // A post written in one block.body, with a nested section and a block without a renderer.
        ["designed-body.en"] = () => DesignedBodyTests.RenderAsync(amp: true),
        // The published pages: DynamicFields' PageHead (Open Graph, hreflang, JSON-LD with the publisher).
        ["published.en"] = () => DesignedHeadTests.RenderPageAsync(amp: true, "en"),
        ["published.ar"] = () => DesignedHeadTests.RenderPageAsync(amp: true, "ar"),
        // Every block the AMP renderer has, in each direction; Arabic with a tenant's brand.
        ["every-block.en"] = () => Bench.Renderer().AmpAsync(EveryBlock(English), EveryBlockDesign, new RenderSettings()),
        ["every-block.ar"] = () => Bench.Renderer().AmpAsync(EveryBlock(Arabic), EveryBlockDesign,
            new RenderSettings { Theme = new RenderTheme("#0A7C3E", "#C2185B", "Tajawal, 'Noto Sans Arabic', sans-serif") })
    };

    private sealed record Words(string Culture, string Headline, string Summary, string Heading, string Text, string Paragraph, string Quote,
        string SaidBy, string Caption, string Section, string Deep, string Gallery, string Video, string Audio, string Posts, string Item);

    private static readonly Words English = new("en", "Final day at the venue", "The last day, in pictures.", "The morning", "Doors opened at nine.",
        "The crowd was large.\n\nThe <b>queue</b> reached the river.", "We will be back next year.", "The organizer", "The main stage",
        "The evening", "The last song ended at midnight.", "More pictures", "Highlights", "The closing speech", "More news", "First");

    private static readonly Words Arabic = new("ar", "اليوم الأخير في المهرجان", "اليوم الأخير بالصور.", "الصباح", "فُتحت الأبواب في التاسعة.",
        "كان الحضور كبيرًا.\n\nامتد <b>الطابور</b> حتى النهر.", "سنعود في العام القادم.", "المنظّم", "المسرح الرئيسي",
        "المساء", "انتهت آخر أغنية عند منتصف الليل.", "صور أخرى", "أبرز اللحظات", "كلمة الختام", "أخبار أخرى", "الأول");

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static RenderBlock Block(string id, string field, object content, object? style = null, params RenderBlock[] children) =>
        new(id, "n-" + id, field, 1, Json(content), Json(style ?? new { }), children);

    private static readonly object WithdrawnImage = new { withdrawn = new { reason = "legal", at = "2026-12-05T00:00:00Z" }, itemId = "x", width = 1200, height = 675 };

    private static RenderDocument EveryBlock(Words w)
    {
        var related = w.Culture == "ar" ? "/ar/news/" : "/en/news/";
        IReadOnlyList<RenderBlock> contents =
        [
            Block("lead-image", "block.image", new { image = "asset-1", alt = w.Caption, caption = w.Caption, credit = "Photo: Ali" },
                new { aspect = "16-9", width = new { @base = "full", md = "wide" } }),
            Block("body", "block.body", new { }, null,
                Block("heading", "block.heading", new { text = w.Heading }, new { level = "h2", align = "center" }),
                Block("text", "block.text", new { text = w.Text }, new { tone = "muted", size = new { @base = "md", lg = "lg" } }),
                Block("paragraph", "block.paragraph", new { text = w.Paragraph }, new { tone = "accent", spacing = "md" }),
                Block("quote", "block.quote", new { text = w.Quote, saidBy = w.SaidBy, source = "Example News" }),
                Block("free-image", "block.image", new { image = "asset-2", alt = w.Caption }, new { aspect = "auto" }),
                Block("withdrawn-image", "block.image", new { image = WithdrawnImage, alt = w.Caption }),
                Block("gallery", "block.gallery", new { title = w.Gallery }, new { columns = new { @base = "2", lg = "3" } },
                    Block("g1", "block.image", new { image = "asset-3", alt = "1" }),
                    Block("g2", "block.image", new { image = "asset-4", alt = "2" }),
                    Block("g3", "block.image", new { image = WithdrawnImage, alt = "3" })),
                Block("player", "block.video", new { video = "https://www.youtube.com/watch?v=abc123", title = w.Video }, new { aspect = "16-9" }),
                Block("file-video", "block.video", new { video = "asset-video", title = w.Video, description = w.Caption, thumbnail = "asset-1" }),
                Block("audio", "block.audio", new { audio = "asset-audio", title = w.Audio }),
                // DynamicFields' Embed kind (research #19): each provider's AMP component.
                Block("embed-x", "block.embed", new { url = "https://x.com/newsroom/status/1234567890123", caption = w.Caption }),
                Block("embed-youtube", "block.embed", new { url = "https://youtu.be/dQw4w9WgXcQ" }, new { width = "wide" }),
                Block("embed-instagram", "block.embed", new { url = "https://www.instagram.com/p/CxYz123AbC/" }),
                Block("embed-facebook", "block.embed", new { url = "https://www.facebook.com/newsroom/videos/1234567890/" }),
                Block("section", "block.section", new { heading = w.Section }, new { level = "h3" },
                    Block("deep", "block.paragraph", new { text = w.Deep })),
                // Proposal #20: a factbox and a note of each kind (DynamicFields' boxes, NewsBoxes).
                Block("factbox", "block.factbox", new { title = w.Section, items = new[] { "Founded: 1952", "Staff: 40,000" }, source = w.SaidBy },
                    new { tone = "muted" }),
                Block("correction", "block.correction", new { kind = "correction", text = w.Deep, date = "2026-12-01" }),
                Block("update", "block.correction", new { kind = "update", text = w.Text, date = "2026-12-02" }),
                Block("clarification", "block.correction", new { kind = "clarification", text = w.Quote, date = "2026-12-03" }),
                // A block without a renderer of its own.
                Block("stats", "block.stats", new { title = "Facts", count = 40000 }, null,
                    Block("fact", "block.text", new { text = "40,000" }))),
            Block("posts", "block.posts", new { source = "latest", heading = w.Posts })
        ];
        return new RenderDocument("post.news", w.Culture, w.Headline,
            Json(new
            {
                headline = w.Headline, description = w.Summary, image = "asset-hero", author = "Mona", datePublished = "2026-11-20T09:00:00Z",
                keywords = new[] { "k1", "k2" }, section = "t1", source = "https://example.org/report"
            }),
            contents, RenderDocument.DirectionOf(w.Culture), w.Summary,
            CanonicalUrl: $"https://news.example/{w.Culture}/news/final-day",
            JsonLd: Bench.JsonLd,
            Values: new Dictionary<string, RenderValue>
            {
                ["headline"] = new("Text"), ["description"] = new("Text"), ["image"] = new("Asset", "Main image"), ["author"] = new("Text", "Author"),
                ["datePublished"] = new("DateTime", "Published"), ["keywords"] = new("Keyword", "Keywords", Multiple: true),
                ["section"] = new("Term", "Section"), ["source"] = new("Url", "Source")
            },
            Assets: new Dictionary<string, RenderAsset>
            {
                ["asset-hero"] = new("https://cdn.news.example/hero.jpg", 1600, 900, "image/jpeg"),
                ["asset-1"] = new("https://cdn.news.example/1.jpg", 1600, 900, "image/jpeg"),
                ["asset-2"] = new("https://cdn.news.example/2.jpg", 800, 1000, "image/jpeg"),
                ["asset-3"] = new("https://cdn.news.example/3.jpg", 1200, 800, "image/jpeg"),
                ["asset-video"] = new("https://cdn.news.example/clip.mp4", 1280, 720, "video/mp4"),
                ["asset-audio"] = new("/api/storage/items/asset-audio/content", EncodingFormat: "audio/mpeg")
            },
            Terms: new Dictionary<string, RenderTerm>
            {
                [RenderTerm.Key("Keyword", "k1")] = new(w.Culture == "ar" ? "انتخابات" : "Elections", $"/{w.Culture}/topics/elections"),
                [RenderTerm.Key("Keyword", "k2")] = new(w.Culture == "ar" ? "موسيقى" : "Music"),
                [RenderTerm.Key("Term", "t1")] = new(w.Culture == "ar" ? "ثقافة" : "Culture", $"/{w.Culture}/culture")
            },
            PostLists: new Dictionary<string, RenderPostList>
            {
                ["posts"] = new("card", 3,
                [
                    new(w.Item, related + "a", "Short.",
                        "<div data-df-field=\"post.news\" data-df-display=\"card\"><a href=\"" + related + "a\"><amp-img src=\"/i/a.jpg\" alt=\"A\" width=\"1280\" height=\"720\" layout=\"responsive\"></amp-img><h3>" + w.Item + "</h3></a></div>"),
                    new("Second <b>", related + "b", "Short."),
                    new("Third", related + "c", null,
                        "<div data-df-field=\"post.news\"><amp-layout layout=\"responsive\" width=\"1200\" height=\"675\" role=\"img\" aria-label=\"Image withdrawn\" data-df-withdrawn=\"legal\"><div aria-hidden=\"true\">Image withdrawn</div></amp-layout></div>")
                ], Amp: true)
            });
    }

    /// <summary>A header with the root values, the lead image beside the body, an aside with the post list and related links.</summary>
    private static RenderDesign EveryBlockDesign { get; } = MakeDesign();

    private static RenderDesign MakeDesign()
    {
        static IReadOnlyDictionary<string, string> T(params (string, string)[] tokens) => tokens.ToDictionary(t => t.Item1, t => t.Item2, StringComparer.Ordinal);
        IReadOnlyList<RenderRegion> regions =
        [
            new("page", "Section", Tokens: T(("layout", "standard"))),
            new("head", "Row", "page", 0, Tokens: T(("bg", "primary"), ("spacing", "lg"))),
            new("main", "Row", "page", 1, Tokens: T(("columns", "3"))),
            new("article", "Column", "main", 0, Span: "2"),
            new("aside", "Column", "main", 1, Tokens: T(("bg", "surface"), ("fg", "secondary")))
        ];
        var related = Json(new { items = new object[] { new { title = "Earlier coverage", permalink = "/news/earlier" }, new { title = "Report", permalink = "https://example.org/report" } } });
        IReadOnlyList<RenderPlacement> placements =
        [
            new("prop:headline", "head", 0, Tokens: T(("font", "heading"), ("weight", "bold"))),
            new("prop:description", "head", 1),
            new("prop:image", "head", 2),
            new("prop:author", "head", 3),
            new("prop:datePublished", "head", 4),
            new("prop:keywords", "head", 5),
            new("prop:section", "head", 6),
            new("prop:source", "head", 7),
            new("content:lead-image", "article", 0),
            new(RenderPlacement.Body, "article", 1),
            new("content:posts", "aside", 0),
            new("block:rel-1", "aside", 1, Block: new RenderBlockPart(BlockCatalog.RelatedLinks, related))
        ];
        var view = new RenderView(regions, placements);
        return new RenderDesign(view, view, view, view);
    }
}
