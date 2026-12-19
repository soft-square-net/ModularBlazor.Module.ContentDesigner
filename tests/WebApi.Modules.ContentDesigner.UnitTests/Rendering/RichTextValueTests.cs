using System.Net;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Rendering;

/// <summary>
/// A RichText value of the post placed as <c>prop:{key}</c> (a recipe's instructions in the default design) shows as
/// formatted, sanitised HTML, as a paragraph block does: on the web page, on the AMP page and in the draft preview.
/// </summary>
public class RichTextValueTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly FieldVersionInfo Kind = new("post.recipe", 1, "Recipe",
    [
        new("headline", "Title", "Text", true, false, "name"),
        new("recipeInstructions", "Instructions", "RichText", true, false, "recipeInstructions")
    ], []);

    private static readonly RenderField Recipe = new("post.recipe", 1, "Recipe", "Recipe",
    [
        new RenderProperty("headline", "Title", PropertyKind.Text, SchemaProperty: "name"),
        new RenderProperty("recipeInstructions", "Instructions", PropertyKind.RichText, SchemaProperty: "recipeInstructions")
    ], CanBeRoot: true, UrlPrefix: "recipes");

    private static JsonElement Stored(string instructions) => JsonSerializer.SerializeToElement(new
    {
        schemaId = "post.recipe",
        schemaVersion = 1,
        content = new { headline = "Lentil soup", recipeInstructions = instructions },
        style = new { },
        children = Array.Empty<object>()
    });

    private static DesignWorkbench Workbench()
    {
        var fields = Bench.Fields(kind: Kind);
        fields.GetRenderFieldAsync("post.recipe", Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<RenderField?>(Recipe));
        return Bench.Workbench(fields);
    }

    private static DesignViews Views()
    {
        var view = new ViewDesign([new("main", RegionKind.Section)],
            [new("prop:headline", "main", 0), new("prop:recipeInstructions", "main", 1)]);
        return new DesignViews(view, ViewDesign.Inherit(ViewKind.Mobile), ViewDesign.Inherit(ViewKind.Mobile), ViewDesign.Inherit(ViewKind.Mobile));
    }

    private static string Body(string html) => html[html.IndexOf("<body", StringComparison.Ordinal)..];

    private static async Task<string> PublishedAsync(string instructions, bool amp)
    {
        var post = new PublishedPost(7, "pub-7", Samples.Permalink, "Lentil soup", new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero),
            "post.recipe", 1, Stored(instructions), [], "post.recipe", "/en/recipes/lentil-soup")
        {
            OriginalLanguage = "en",
            Addresses = [("en", "/en/recipes/lentil-soup")]
        };
        var design = new PublishedDesign(1, Views(), 1, new Dictionary<string, int>(), new Dictionary<string, string>(), "editor", DateTimeOffset.UnixEpoch);
        var page = await Workbench().RenderPublishedAsync(design, post, amp, "en", Ct, new Dictionary<string, RenderPostList>());
        if (amp) page.AmpIssues.ShouldBeEmpty(string.Join("; ", page.AmpIssues.Select(i => $"{i.Rule}: {i.Message}")));
        return Body(page.Html);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARichTextValueShowsFormatted(bool amp)
    {
        var body = await PublishedAsync("<ol><li>Rinse the lentils.</li><li>Simmer.</li></ol>", amp);

        body.ShouldContain("<li>Rinse the lentils.</li>");
        body.ShouldContain("<ol>");
        body.ShouldContain("data-mb-prop=\"recipeInstructions\"");
        body.ShouldNotContain("&lt;ol");
        body.ShouldNotContain("&lt;li");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARichTextValueIsSanitised(bool amp)
    {
        var body = await PublishedAsync("<p onclick=\"steal()\">Stir</p><script>steal()</script>", amp);

        body.ShouldContain("Stir</p>");
        body.ShouldNotContain("<script>steal");
        body.ShouldNotContain("onclick");
    }

    [Fact]
    public async Task PlainTextKeepsItsParagraphsAndLines()
    {
        var body = WebUtility.HtmlDecode(await PublishedAsync("Rinse.\nDrain.\n\nSimmer.", amp: false));

        body.ShouldContain("<p>Rinse.<br");
        body.ShouldContain("<p>Simmer.</p>");
    }

    [Fact]
    public async Task TheDraftPreviewShowsItFormattedToo()
    {
        var post = new ContentPost(7, "pub-7", Samples.Permalink, "Lentil soup", "post.recipe", 1, 3,
            Stored("<ol><li>Rinse the lentils.</li></ol>"), [], UrlPrefix: "recipes");

        var body = Body((await Workbench().RenderDraftAsync(Views(), post, false, "en", Ct)).Html);

        body.ShouldContain("<li>Rinse the lentils.</li>");
        body.ShouldNotContain("&lt;ol");
    }
}
