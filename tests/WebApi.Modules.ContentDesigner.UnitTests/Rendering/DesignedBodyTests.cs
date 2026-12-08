using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Rendering;

/// <summary>
/// A post written the way posts are today: its contents inside one <c>block.body</c> (headings, paragraphs, a section
/// with its own contents, an image). The design places the <c>body</c>; the published page must show every content of
/// it, on the web and on the AMP page (browser test P2: the article had no body).
/// Golden files: Golden/designed-body.{web|amp}.html hold the page's body; <c>UPDATE_GOLDEN=1</c> rewrites them, and a
/// missing file is written and fails the test.
/// </summary>
public partial class DesignedBodyTests
{
    private const string BodyId = "66666666-6666-6666-6666-666666666666";

    private const string DocumentJson = """
    {
      "schemaId": "post.news", "schemaVersion": 2,
      "content": { "headline": "Final day at the venue", "description": "The last day, in pictures.", "image": "asset-hero",
                   "author": "Mona", "datePublished": "2026-11-20T09:00:00Z" },
      "style": {},
      "children": [
        { "nodeId": "n-body", "schemaId": "block.body", "schemaVersion": 1, "content": {}, "style": {}, "children": [
            { "nodeId": "n-heading", "schemaId": "block.heading", "schemaVersion": 1, "content": { "text": "The morning" }, "style": { "level": "h2" }, "children": [] },
            { "nodeId": "n-paragraph", "schemaId": "block.paragraph", "schemaVersion": 1, "content": { "text": "Doors opened at nine." }, "style": {}, "children": [] },
            { "nodeId": "n-section", "schemaId": "block.section", "schemaVersion": 1, "content": { "heading": "The evening" }, "style": {}, "children": [
                { "nodeId": "n-deep", "schemaId": "block.paragraph", "schemaVersion": 1, "content": { "text": "The last song ended at midnight." }, "style": {}, "children": [] },
                { "nodeId": "n-image", "schemaId": "block.image", "schemaVersion": 1,
                  "content": { "image": "asset-1", "alt": "The stage", "caption": "The main stage" }, "style": { "aspect": "16-9" }, "children": [] } ] },
            { "nodeId": "n-custom", "schemaId": "block.factbox", "schemaVersion": 1, "content": { "title": "Facts" }, "style": {}, "children": [
                { "nodeId": "n-fact", "schemaId": "block.text", "schemaVersion": 1, "content": { "text": "40,000 people came." }, "style": {}, "children": [] } ] }
        ] }
      ]
    }
    """;

    private static ContentPost Post() => Samples.Post() with
    {
        Document = JsonDocument.Parse(DocumentJson).RootElement.Clone(),
        Contents = [new(BodyId, "n-body", "block.body", 1, 0, true, 1, 1, null, "accepted")]
    };

    /// <summary>The sample design without its image placement: the head's values, then the body.</summary>
    private static DesignViews Design()
    {
        var views = Samples.Design();
        ViewDesign Strip(ViewDesign v) => v with { Placements = [.. v.AllPlacements.Where(p => p.Part != "content:" + Samples.Image)] };
        return views with { Mobile = Strip(views.Mobile), Desktop = Strip(views.Desktop) };
    }

    private static Task<soft.square.net.ContentDesigner.Rendering.RenderedPage> Render(bool amp) => RenderAsync(amp);

    /// <summary>The page, for <see cref="AmpPagesTests"/> too.</summary>
    internal static Task<soft.square.net.ContentDesigner.Rendering.RenderedPage> RenderAsync(bool amp) =>
        Bench.Workbench().RenderDraftAsync(Design(), Post(), amp, null, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryContentOfTheBodyRenders(bool amp)
    {
        var html = (await Render(amp)).Html;

        html.ShouldContain("data-mb-block=\"block.body\"");
        html.ShouldContain(">The morning</h2>");
        html.ShouldContain("Doors opened at nine.");
        // A section: its heading, then its own contents.
        html.ShouldContain("<section data-mb-block=\"block.section\"><h2>The evening</h2>");
        html.ShouldContain("The last song ended at midnight.");
        html.ShouldContain("The main stage");
        // A container without a renderer of its own still shows its contents.
        html.ShouldContain("40,000 people came.");
        // In reading order.
        html.IndexOf("The morning", StringComparison.Ordinal).ShouldBeLessThan(html.IndexOf("The evening", StringComparison.Ordinal));
        html.IndexOf("midnight", StringComparison.Ordinal).ShouldBeLessThan(html.IndexOf("40,000", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheAmpPageUsesAmpComponentsInsideTheBodyAndPassesTheChecks()
    {
        var page = await Render(amp: true);

        page.AmpIssues.ShouldBeEmpty(string.Join("; ", page.AmpIssues.Select(i => i.Message)));
        page.Html.ShouldContain("<amp-img");
        Regex.IsMatch(page.Html, @"<img[\s>]").ShouldBeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBodyMatchesItsGoldenFile(bool amp) =>
        Golden($"designed-body.{(amp ? "amp" : "web")}", BodyOf((await Render(amp)).Html));

    /// <summary>The page's body element, one element per line, so a change reads well in a diff.</summary>
    internal static string BodyOf(string html)
    {
        var start = html.IndexOf("<body>", StringComparison.Ordinal);
        var end = html.LastIndexOf("</body>", StringComparison.Ordinal);
        return Lines(html[start..(end + "</body>".Length)]);
    }

    internal static string Lines(string html) => Tag().Replace(html, "\n<").TrimStart('\n') + "\n";

    /// <summary>
    /// The text of a <c>time</c> element is elided: how a date reads depends on the machine's culture data (ICU puts a
    /// narrow no-break space before AM on Linux). Its <c>datetime</c> stays.
    /// </summary>
    internal static void Golden(string name, string actual, [CallerFilePath] string here = "")
    {
        actual = TimeText().Replace(actual, "$1…$2");
        var path = Path.Combine(Path.GetDirectoryName(here)!, "Golden", name + ".html");
        if (Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1" || !File.Exists(path))
        {
            var existed = File.Exists(path);
            File.WriteAllText(path, actual);
            if (!existed) Assert.Fail($"Golden file {name}.html was missing and has been written; check it and run again.");
            return;
        }
        actual.ReplaceLineEndings("\n").ShouldBe(File.ReadAllText(path).ReplaceLineEndings("\n"), $"Golden/{name}.html (UPDATE_GOLDEN=1 rewrites it)");
    }

    [GeneratedRegex("<(?!/)")]
    private static partial Regex Tag();

    [GeneratedRegex("(<time [^>]*>)[^<]*(</time>)")]
    private static partial Regex TimeText();
}
