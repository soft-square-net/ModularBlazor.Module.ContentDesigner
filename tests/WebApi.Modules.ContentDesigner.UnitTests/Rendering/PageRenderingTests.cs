using System.Text.RegularExpressions;
using soft.square.net.ContentDesigner.Rendering.Amp;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Rendering;

/// <summary>The sample news post rendered through the workbench: the responsive page and the AMP page.</summary>
public class PageRenderingTests
{
    private static async Task<string> Canonical(DesignViews? views = null, string? culture = null) =>
        (await Bench.Workbench().RenderDraftAsync(views ?? Samples.Design(), Samples.Post(), amp: false, culture, TestContext.Current.CancellationToken)).Html;

    private static Task<soft.square.net.ContentDesigner.Rendering.RenderedPage> Amp(DesignViews? views = null) =>
        Bench.Workbench().RenderDraftAsync(views ?? Samples.Design(), Samples.Post(), amp: true, null, TestContext.Current.CancellationToken);

    [Fact]
    public async Task ADraftWithoutACultureOpensInTheTenantsDefaultArabicRightToLeft()
    {
        // contentdesigner.studio.defaultCulture: "ar" unless the tenant changes it (template library plan, decision 1).
        var arabic = await Bench.Workbench(options: new ContentDesignerOptions { SiteBaseUrl = "https://news.example" })
            .RenderDraftAsync(Samples.Design(), Samples.Post(), amp: false, null, TestContext.Current.CancellationToken);
        arabic.Html.ShouldStartWith("<!doctype html><html lang=\"ar\" dir=\"rtl\">");

        var french = await Bench.Workbench(options: new ContentDesignerOptions { SiteBaseUrl = "https://news.example", Studio = new StudioOptions { DefaultCulture = "fr" } })
            .RenderDraftAsync(Samples.Design(), Samples.Post(), amp: false, null, TestContext.Current.CancellationToken);
        french.Html.ShouldStartWith("<!doctype html><html lang=\"fr\" dir=\"ltr\">");

        // The culture asked for comes first.
        var english = await Bench.Workbench(options: new ContentDesignerOptions { SiteBaseUrl = "https://news.example" })
            .RenderDraftAsync(Samples.Design(), Samples.Post(), amp: false, "en", TestContext.Current.CancellationToken);
        english.Html.ShouldStartWith("<!doctype html><html lang=\"en\" dir=\"ltr\">");
    }

    [Fact]
    public async Task TheCanonicalPageIsAWholeDocument()
    {
        var html = await Canonical();
        html.ShouldStartWith("<!doctype html><html lang=\"en\" dir=\"ltr\"><head><meta charset=\"utf-8\">");
        html.ShouldContain("<title>Final day at the venue</title>");
        html.ShouldContain("<link rel=\"canonical\" href=\"https://news.example/news/final-day\">");
        html.ShouldContain("<link rel=\"amphtml\" href=\"https://news.example/amp/pub-7/final-day\">");
        html.ShouldContain("<meta name=\"description\" content=\"The last day, in pictures.\">");
        html.ShouldContain("<article data-mb-page");
    }

    [Fact]
    public async Task JsonLdCannotCloseItsScript()
    {
        var html = await Canonical();
        html.ShouldContain("<script type=\"application/ld+json\">");
        html.ShouldNotContain("Final </script> day");
        html.ShouldContain("Final \\u003c/script\\u003e day");
    }

    [Fact]
    public async Task TheViewsMergeIntoBreakpointAttributes()
    {
        var html = await Canonical();
        html.ShouldContain("data-mb-region=\"row\" data-mb-region-id=\"body\"");
        // The body has one column on phones, three on desktops.
        html.ShouldContain("data-mb-columns=\"1\" data-mb-columns-lg=\"3\" data-mb-region=\"row\" data-mb-region-id=\"body\"");
        // The image's own style: full width, wide from tablets on.
        html.ShouldContain("data-mb-width-md=\"wide\"");
        // Desktop shows the image after the items: the DOM keeps Mobile's order, with order attributes for desktop.
        html.ShouldContain("data-mb-order-lg=");
        html.IndexOf("data-mb-block=\"block.image\"", StringComparison.Ordinal)
            .ShouldBeLessThan(html.IndexOf("data-mb-block=\"block.heading\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AViewCanHideAPart()
    {
        var views = Samples.Design();
        var desktop = views.Desktop with
        {
            Placements = [.. views.Desktop.AllPlacements.Select(p => p.Part == "prop:description" ? p with { Hidden = true } : p)]
        };
        (await Canonical(views with { Desktop = desktop })).ShouldContain("data-mb-hidden-lg=\"true\"");
    }

    [Fact]
    public async Task PlainTextParagraphsSplitAndKeepTheirFormatting()
    {
        var html = await Canonical();
        html.ShouldContain("<p>Doors opened at nine.</p>");
        html.ShouldContain("<p>The crowd <b>was</b> large.</p>");
        html.ShouldContain("The main stage");
        html.ShouldContain("Photo: Ali");
    }

    // The rich-text editor's markup (#17): formatted on the page, sanitized, never shown as tags.
    private const string EditorMarkup =
        "<h1 onclick=\"x()\">Overview</h1><p>The crowd <strong>was</strong> <em>large</em>, " +
        "<a href=\"https://news.example/more\">more</a> <a href=\"javascript:alert(1)\">here</a>.</p>" +
        "<ul><li>One</li></ul><blockquote><p>Quote</p></blockquote><script>alert(2)</script><img src=x onerror=alert(3)>";

    private static soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports.ContentPost WithParagraph(string text)
    {
        var document = System.Text.Json.Nodes.JsonNode.Parse(Samples.DocumentJson)!;
        document["children"]![1]!["content"]!["text"] = text;
        return Samples.Post() with { Document = System.Text.Json.JsonSerializer.SerializeToElement(document) };
    }

    [Fact]
    public async Task EditorMarkupIsRenderedSanitized()
    {
        var html = (await Bench.Workbench().RenderDraftAsync(Samples.Design(), WithParagraph(EditorMarkup), amp: false, null,
            TestContext.Current.CancellationToken)).Html;
        html.ShouldContain("<h2>Overview</h2>");
        html.ShouldContain("<p>The crowd <strong>was</strong> <em>large</em>, <a href=\"https://news.example/more\" rel=\"noopener\">more</a> <a>here</a>.</p>");
        html.ShouldContain("<ul><li>One</li></ul><blockquote><p>Quote</p></blockquote>");
        html.ShouldNotContain("&lt;p&gt;");
        html.ShouldNotContain("onclick");
        html.ShouldNotContain("alert(");
        html.ShouldNotContain("onerror");
    }

    [Fact]
    public async Task EditorMarkupKeepsTheAmpPageValid()
    {
        var page = await Bench.Workbench().RenderDraftAsync(Samples.Design(), WithParagraph(EditorMarkup), amp: true, null,
            TestContext.Current.CancellationToken);
        page.AmpIssues.ShouldBeEmpty(string.Join("; ", page.AmpIssues.Select(i => i.Message)));
        page.Html.ShouldContain("<strong>was</strong>");
        page.Html.ShouldNotContain("alert(");
    }

    [Fact]
    public async Task ARightToLeftCultureTurnsThePage() =>
        (await Canonical(culture: "ar")).ShouldStartWith("<!doctype html><html lang=\"ar\" dir=\"rtl\">");

    [Fact]
    public async Task TheAmpPagePassesTheAmpChecks()
    {
        var page = await Amp();
        page.AmpIssues.ShouldBeEmpty(string.Join("; ", page.AmpIssues.Select(i => i.Message)));
        page.CssBytes.ShouldBeGreaterThan(0);
        page.CssBytes.ShouldBeLessThan(AmpStyles.MaxBytes);
    }

    [Fact]
    public async Task TheAmpPageUsesAmpComponents()
    {
        var html = (await Amp()).Html;
        html.ShouldStartWith("<!doctype html><html amp ");
        html.ShouldContain("<amp-img");
        html.ShouldContain("<amp-carousel");
        html.ShouldContain("<amp-iframe");
        html.ShouldContain("https://www.youtube.com/embed/abc123");
        html.ShouldContain(AmpChecker.ExtensionScript("amp-carousel"));
        html.ShouldContain(AmpChecker.ExtensionScript("amp-iframe"));
        html.ShouldNotContain(AmpChecker.ExtensionScript("amp-audio"));
        html.ShouldNotContain("rel=\"stylesheet\"");
        Regex.IsMatch(html, "<img[\\s>]").ShouldBeFalse();
    }

    /// <summary>MD3: a withdrawn file inside the body or a gallery keeps its box on the published pages.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithdrawnImagesNestedInTheBodyKeepTheirBox(bool amp)
    {
        const string gone = """{ "withdrawn": { "reason": "legal", "at": "2026-12-05T00:00:00Z" }, "itemId": "x", "width": 1200, "height": 675 }""";
        var json = Samples.DocumentJson.Replace("\"asset-1\"", gone).Replace("\"asset-2\"", gone);
        var post = Samples.Post() with { Document = System.Text.Json.JsonDocument.Parse(json).RootElement.Clone() };

        var page = await Bench.Workbench().RenderDraftAsync(Samples.Design(), post, amp, null, TestContext.Current.CancellationToken);

        Regex.Matches(page.Html, "data-cd-withdrawn=\"image\"").Count.ShouldBe(2); // the body's image and the gallery's
        page.Html.ShouldNotContain("withdrawn&quot;");
        if (amp) page.AmpIssues.ShouldBeEmpty(string.Join("; ", page.AmpIssues.Select(i => i.Message)));
    }
}
