using System.Net;
using System.Text.Json.Nodes;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Rendering;

/// <summary>
/// A yes-or-no value is stored as a JSON boolean, and a page answers it in its own language (نعم or لا, Yes or No), never
/// with <c>true</c> or <c>false</c>: a value placed as <c>prop:{key}</c> and a value of a block without a renderer of its
/// own, on the web page, on the AMP page and in the draft preview. The JSON-LD keeps the boolean, and a text is left as it
/// was typed.
/// </summary>
public class BooleanValueTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JsonElement Stored(object free, object parking) => JsonSerializer.SerializeToElement(new
    {
        schemaId = "post.event",
        schemaVersion = 1,
        content = new { headline = "Book fair", free },
        style = new { },
        children = new[]
        {
            new { nodeId = "n-venue", schemaId = "block.venue", schemaVersion = 1, content = new { parking }, style = new { }, children = Array.Empty<object>() }
        }
    });

    private static readonly FieldVersionInfo Kind = new("post.event", 1, "Event",
    [
        new("headline", "Headline", "Text", true, false, "headline"),
        new("free", "Free entry", "Boolean", false, false, "isAccessibleForFree")
    ], []);

    /// <summary>The kind as DynamicFields' renderer reads it, for the published page's head and its JSON-LD.</summary>
    private static readonly RenderField Event = new("post.event", 1, "Event", "Event",
    [
        new RenderProperty("headline", "Headline", PropertyKind.Text, SchemaProperty: "headline"),
        new RenderProperty("free", "Free entry", PropertyKind.Boolean, SchemaProperty: "isAccessibleForFree")
    ], CanBeRoot: true, UrlPrefix: "events");

    private static DesignWorkbench Workbench()
    {
        var fields = Bench.Fields(kind: Kind);
        fields.GetRenderFieldAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<RenderField?>(call.ArgAt<string>(0) switch
            {
                "post.event" => Event,
                "block.venue" => new RenderField("block.venue", 1, "Venue", "Place", [new RenderProperty("parking", "Parking", PropertyKind.Boolean)]),
                _ => null
            }));
        return Bench.Workbench(fields);
    }

    private static DesignViews Views()
    {
        var view = new ViewDesign([new("main", RegionKind.Section)],
            [new("prop:headline", "main", 0), new("prop:free", "main", 1), new("content:venue", "main", 2)]);
        return new DesignViews(view, ViewDesign.Inherit(ViewKind.Mobile), ViewDesign.Inherit(ViewKind.Mobile), ViewDesign.Inherit(ViewKind.Mobile));
    }

    /// <summary>The published page's HTML as a reader reads it (the renderer writes Arabic as character references).</summary>
    private static async Task<string> PublishedAsync(string culture, bool amp, object free, object parking)
    {
        var path = $"/{culture}/events/book-fair";
        var post = new PublishedPost(7, "pub-7", Samples.Permalink, "Book fair", new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero),
            "post.event", 1, Stored(free, parking), [], "post.event", path)
        {
            OriginalLanguage = culture,
            Addresses = [(culture, path)]
        };
        var design = new PublishedDesign(1, Views(), 1, new Dictionary<string, int>(),
            new Dictionary<string, string> { ["venue"] = "n-venue" }, "editor", DateTimeOffset.UnixEpoch);
        var page = await Workbench().RenderPublishedAsync(design, post, amp, culture, Ct, new Dictionary<string, RenderPostList>());
        if (amp) page.AmpIssues.ShouldBeEmpty(string.Join("; ", page.AmpIssues.Select(i => $"{i.Rule}: {i.Message}")));
        return WebUtility.HtmlDecode(page.Html);
    }

    private static async Task<string> DraftAsync(string culture, bool amp, object free, object parking)
    {
        var post = new ContentPost(7, "pub-7", Samples.Permalink, "Book fair", "post.event", 1, 3, Stored(free, parking),
            [new("venue", "n-venue", "block.venue", 1, 0, false, 1, 1, null, "accepted")], UrlPrefix: "events");
        return WebUtility.HtmlDecode((await Workbench().RenderDraftAsync(Views(), post, amp, culture, Ct)).Html);
    }

    /// <summary>The page's body: its head holds the JSON-LD, which keeps the boolean.</summary>
    private static string Body(string html) => html[html.IndexOf("<body", StringComparison.Ordinal)..];

    [Theory]
    [InlineData("ar", false, true, "نعم")]
    [InlineData("ar", false, false, "لا")]
    [InlineData("ar", true, true, "نعم")]
    [InlineData("ar", true, false, "لا")]
    [InlineData("en", false, true, "Yes")]
    [InlineData("en", false, false, "No")]
    [InlineData("en", true, true, "Yes")]
    [InlineData("en", true, false, "No")]
    public async Task APlacedValueIsAnsweredInThePagesLanguage(string culture, bool amp, bool value, string answer)
    {
        var body = Body(await PublishedAsync(culture, amp, free: value, parking: "Behind the hall"));

        body.ShouldContain($"data-mb-prop=\"free\">{answer}</p>");
        body.ShouldNotContain(">true<");
        body.ShouldNotContain(">false<");
    }

    [Theory]
    [InlineData("ar", false, true, "نعم")]
    [InlineData("ar", false, false, "لا")]
    [InlineData("ar", true, true, "نعم")]
    [InlineData("ar", true, false, "لا")]
    [InlineData("en", false, true, "Yes")]
    [InlineData("en", false, false, "No")]
    [InlineData("en", true, true, "Yes")]
    [InlineData("en", true, false, "No")]
    public async Task ABlockWithoutARendererAnswersInThePagesLanguage(string culture, bool amp, bool value, string answer)
    {
        var body = Body(await PublishedAsync(culture, amp, free: "By invitation", parking: value));

        body.ShouldContain($"<dt>parking</dt><dd>{answer}</dd>");
        body.ShouldNotContain(">true<");
        body.ShouldNotContain(">false<");
    }

    [Theory]
    [InlineData("ar", false, true, "نعم", "لا")]
    [InlineData("ar", false, false, "لا", "نعم")]
    [InlineData("ar", true, true, "نعم", "لا")]
    [InlineData("ar", true, false, "لا", "نعم")]
    [InlineData("en", false, true, "Yes", "No")]
    [InlineData("en", false, false, "No", "Yes")]
    [InlineData("en", true, true, "Yes", "No")]
    [InlineData("en", true, false, "No", "Yes")]
    public async Task TheDraftPreviewAnswersInTheLanguageAskedFor(string culture, bool amp, bool value, string answer, string other)
    {
        var body = Body(await DraftAsync(culture, amp, free: value, parking: !value));

        body.ShouldContain($"data-mb-prop=\"free\">{answer}</p>");
        body.ShouldContain($"<dt>parking</dt><dd>{other}</dd>");
        body.ShouldNotContain(">true<");
        body.ShouldNotContain(">false<");
    }

    [Theory]
    [InlineData("ar-EG", "نعم")]
    [InlineData("AR", "نعم")]
    [InlineData("en-GB", "Yes")]
    [InlineData("fr", "Yes")]
    public async Task ARegionAnswersAsItsLanguageAndAnotherLanguageInEnglish(string culture, string answer)
    {
        var body = Body(await DraftAsync(culture, amp: false, free: true, parking: "Behind the hall"));

        body.ShouldContain($"data-mb-prop=\"free\">{answer}</p>");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AListOfAnswersIsAnsweredOneByOne(bool amp)
    {
        var body = Body(await PublishedAsync("en", amp, free: new[] { true, false }, parking: new[] { false, true }));

        body.ShouldContain("data-mb-prop=\"free\">Yes, No</p>");
        body.ShouldContain("<dt>parking</dt><dd>No</dd><dd>Yes</dd>");
    }

    [Theory]
    [InlineData("ar")]
    [InlineData("en")]
    public async Task ATextThatSaysTrueIsLeftAsItWasTyped(string culture)
    {
        var body = Body(await PublishedAsync(culture, amp: false, free: "true", parking: "false"));

        body.ShouldContain("data-mb-prop=\"free\">true</p>");
        body.ShouldContain("<dt>parking</dt><dd>false</dd>");
    }

    [Theory]
    [InlineData("ar", false, true)]
    [InlineData("ar", false, false)]
    [InlineData("ar", true, true)]
    [InlineData("ar", true, false)]
    [InlineData("en", false, true)]
    [InlineData("en", false, false)]
    [InlineData("en", true, true)]
    [InlineData("en", true, false)]
    public async Task TheJsonLdKeepsTheBoolean(string culture, bool amp, bool value)
    {
        var html = await PublishedAsync(culture, amp, free: value, parking: "Behind the hall");

        const string open = "<script type=\"application/ld+json\">";
        var start = html.IndexOf(open, StringComparison.Ordinal);
        start.ShouldBeGreaterThan(-1);
        start += open.Length;
        var jsonLd = JsonNode.Parse(html[start..html.IndexOf("</script>", start, StringComparison.Ordinal)])!;

        var free = jsonLd["isAccessibleForFree"].ShouldNotBeNull();
        free.GetValueKind().ShouldBe(value ? JsonValueKind.True : JsonValueKind.False);
    }
}
