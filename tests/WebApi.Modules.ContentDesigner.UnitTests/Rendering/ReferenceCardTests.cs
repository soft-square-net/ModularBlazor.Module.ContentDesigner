using soft.square.net.ContentDesigner.Rendering.Amp;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.DynamicFields.Rendering.Host;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Rendering;

/// <summary>
/// Post references (DynamicFields' Reference kind, research #18): a root Reference value is a card of the post as
/// readers get it now (Content's answer), the same markup DynamicFields' displays give it, on the web and on AMP; a post
/// Content does not answer shows the headline it was picked with, a gone one no link. The workbench finds the ids in the
/// document (root and contents) and gives JSON-LD only absolute addresses.
/// </summary>
public class ReferenceCardTests
{
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static readonly object Values = new
    {
        headline = "Budget day",
        related = new object[]
        {
            new { key = "9", text = "Picked headline" }, new { key = "12", text = "An old story" }, new { key = "30", text = "Unknown to Content" }
        }
    };

    private static RenderDocument Document(string? relation = null) =>
        new("post.news", "en", "Budget day", Json(Values), [], "ltr", CanonicalUrl: "https://news.example/en/news/budget-day",
            Values: new Dictionary<string, RenderValue> { ["related"] = new("Reference", "Related", Multiple: true, Relation: relation) },
            Posts: new Dictionary<string, RenderReferencedPost>
            {
                ["9"] = new("Parliament passes the budget", "https://news.example/en/news/budget", "Approved <late> at night.",
                    new RenderAsset("https://news.example/i/budget.jpg", 1280, 720)),
                ["12"] = new("An old story (unpublished)", Live: false)
            });

    private static RenderDesign Design()
    {
        var view = new RenderView([new RenderRegion("main", "Section")], [new RenderPlacement("prop:related", "main", 0)]);
        return new RenderDesign(view, view, view, view);
    }

    private static async Task<List<string>> Cards(bool amp, string? relation = null)
    {
        var renderer = Bench.Renderer();
        var page = amp ? await renderer.AmpAsync(Document(relation), Design(), new RenderSettings()) : await renderer.CanonicalAsync(Document(relation), Design(), new RenderSettings());
        if (amp) page.AmpIssues.ShouldBeEmpty(string.Join("; ", page.AmpIssues.Select(i => i.Message)));
        return [.. System.Text.RegularExpressions.Regex.Matches(page.Html, "<article data-df-card[^>]*>.*?</article>", System.Text.RegularExpressions.RegexOptions.Singleline)
            .Select(m => System.Text.RegularExpressions.Regex.Replace(m.Value, @">\s+<", "><"))];
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EachReferenceIsACardOfThePostAsReadersGetItNow(bool amp)
    {
        var cards = await Cards(amp);

        cards.Count.ShouldBe(3);
        cards.ShouldAllBe(c => c.Contains("data-df-role=\"reference\""));
        var live = cards[0];
        live.ShouldContain("<a href=\"https://news.example/en/news/budget\">Parliament passes the budget</a>");
        live.ShouldContain("Approved &lt;late&gt; at night.");
        var image = System.Text.RegularExpressions.Regex.Match(live, "<(amp-img|img) data-df-card-image[^>]*>");
        image.Groups[1].Value.ShouldBe(amp ? "amp-img" : "img");
        image.Value.ShouldContain("src=\"https://news.example/i/budget.jpg\" width=\"1280\" height=\"720\"");
        image.Value.ShouldMatch("""\salt(=""|\s|>)"""); // decorative: an empty alternative text (written as a bare attribute)
        if (amp) image.Value.ShouldContain("layout=\"responsive\"");
        if (amp) cards.ShouldAllBe(c => !c.Contains("style="));

        // Gone: its last headline, no link; unknown to Content: the headline it was picked with.
        cards[1].ShouldContain("data-df-gone");
        cards[1].ShouldContain("An old story (unpublished)");
        cards[1].ShouldNotContain("<a ");
        cards[2].ShouldContain("Unknown to Content");
        cards[2].ShouldNotContain("<a ");
    }

    [Theory]
    [InlineData(false, null, "mentions")]
    [InlineData(false, "Mentions", "mentions")]
    [InlineData(false, "Citation", "citation")]
    [InlineData(true, "IsPartOf", "isPartOf")]
    [InlineData(true, "is-part-of", "isPartOf")]
    public async Task EachCardNamesTheFieldsRelationAsDynamicFieldsCardDoes(bool amp, string? relation, string schemaName)
    {
        var cards = await Cards(amp, relation);

        cards.Count.ShouldBe(3);
        cards.ShouldAllBe(c => c.Contains($"data-df-relation=\"{schemaName}\""));
    }

    [Fact]
    public void TheAmpStylesheetDrawsTheCardInTheThemesColors()
    {
        AmpStyles.Css.ShouldContain("[data-df-card]{display:grid");
        AmpStyles.Css.ShouldContain("[data-df-card-title] a{color:");
        AmpStyles.Css.ShouldNotContain("!important");
    }

    [Fact]
    public void TheWorkbenchFindsTheReferencedPostsInTheRootAndTheContents()
    {
        var kind = new FieldVersionInfo("post.news", 1, "NewsArticle",
            [new FieldValueInfo("related", "Related", "Reference", false, true, null), new FieldValueInfo("headline", "Headline", "Text", true, false, "headline")], []);
        var block = new FieldVersionInfo("block.see-also", 1, "CreativeWork", [new FieldValueInfo("post", "Post", "Reference", false, false, null)], []);
        var fields = new PostFields(kind, new Dictionary<string, FieldVersionInfo> { [PostFields.Key("block.see-also", 1)] = block });
        var document = Json(new
        {
            content = Values,
            children = new object[]
            {
                new { schemaId = "block.see-also", schemaVersion = 1, content = new { post = new { key = "44", text = "See also" } } },
                new { schemaId = "block.see-also", schemaVersion = 1, content = new { post = new { key = "9", text = "Again" } } }
            }
        });

        DesignWorkbench.ReferenceIds(document, fields).ShouldBe(["9", "12", "30", "44"]);
    }

    [Fact]
    public void JsonLdGetsOnlyAbsoluteAddressesOfLivePosts()
    {
        var workbench = new DesignWorkbench(Bench.Fields(), Substitute.For<IReadRepository<soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate.BlockTemplate>>(),
            Microsoft.Extensions.Options.Options.Create(Bench.Options), Bench.Renderer(), Substitute.For<soft.square.net.WebApi.Contracts.Tenancy.ITenantContext>(),
            Substitute.For<ITermsApi>());
        var referenced = new Dictionary<string, ReferencedPost>
        {
            ["9"] = new("Parliament passes the budget", "/en/news/budget", Image: new ReferencedImage("/i/budget.jpg", 1280, 720)),
            ["12"] = new("An old story", "/en/news/old", Live: false)
        };

        var ld = workbench.JsonLdReferences(referenced)!;
        ld["9"].Path.ShouldBe("https://news.example/en/news/budget");
        ld["12"].Path.ShouldBeNull();

        var cards = workbench.RenderPosts(referenced)!;
        cards["9"].Url.ShouldBe("https://news.example/en/news/budget");
        cards["9"].Image!.Url.ShouldBe("https://news.example/i/budget.jpg");
        cards["12"].Url.ShouldBeNull();
        cards["12"].Live.ShouldBeFalse();

        var head = workbench.HeadPosts(referenced)!;
        head["9"].ShouldBe(new RenderPost("Parliament passes the budget", "https://news.example/en/news/budget"));
        workbench.RenderPosts(new Dictionary<string, ReferencedPost>()).ShouldBeNull();
    }

    [Fact]
    public void TheHeadAndJsonLdCarryTheReferencedPostsSchemaType()
    {
        var workbench = Workbench(Bench.Fields(), null);
        var referenced = new Dictionary<string, ReferencedPost>
        {
            ["9"] = new("Parliament passes the budget", "/en/news/budget", Kind: "post.news", Type: "NewsArticle"),
            ["12"] = new("An old story", Live: false)
        };

        var head = workbench.HeadPosts(referenced)!;
        head["9"].ShouldBe(new RenderPost("Parliament passes the budget", "https://news.example/en/news/budget", Type: "NewsArticle"));
        head["12"].Type.ShouldBeNull(); // unknown: DynamicFields' PageHead says CreativeWork
        workbench.JsonLdReferences(referenced)!["9"].Type.ShouldBe("NewsArticle");
    }

    [Fact]
    public async Task TheReferencedPostsGetTheirKindsSchemaTypeFromDynamicFields()
    {
        var fields = Bench.Fields();
        fields.ListPostKindsAsync(Arg.Any<CancellationToken>()).Returns(new List<PostKindInfo>
        {
            new("post.news", "News", null, "NewsArticle", "news", 1),
            new("post.page", "Page", null, "", null, 1)
        });
        var posts = Substitute.For<IContentApi>();
        posts.ReferencedPostsAsync(Arg.Any<IReadOnlyCollection<string>>(), "en", Arg.Any<CancellationToken>()).Returns(new Dictionary<string, ReferencedPost>
        {
            ["9"] = new("Parliament passes the budget", "/en/news/budget", Kind: "post.news"),
            ["12"] = new("An old story", Live: false),
            ["30"] = new("About us", "/en/about", Kind: "post.page"),
            ["44"] = new("A review", "/en/reviews/x", Kind: "post.review", Type: "Review")
        });
        var kind = new FieldVersionInfo("post.news", 1, "NewsArticle", [new FieldValueInfo("related", "Related", "Reference", false, true, null)], []);
        var document = Json(new
        {
            content = new { related = new object[] { new { key = "9", text = "a" }, new { key = "12", text = "b" }, new { key = "30", text = "c" }, new { key = "44", text = "d" } } }
        });

        var found = await Workbench(fields, posts).ReferencesAsync(document, new PostFields(kind, new Dictionary<string, FieldVersionInfo>()), "en",
            TestContext.Current.CancellationToken);

        found["9"].Type.ShouldBe("NewsArticle");
        found["12"].Type.ShouldBeNull(); // gone: Content does not list its kind
        found["30"].Type.ShouldBeNull(); // its kind has no schema type
        found["44"].Type.ShouldBe("Review"); // a type already known is kept
    }

    [Fact]
    public async Task ReferencedPostsKeepNoTypeWhenDynamicFieldsCannotListTheKinds()
    {
        var fields = Bench.Fields();
        fields.ListPostKindsAsync(Arg.Any<CancellationToken>()).Returns<IReadOnlyList<PostKindInfo>>(_ => throw new HttpRequestException("down"));
        var posts = Substitute.For<IContentApi>();
        posts.ReferencedPostsAsync(Arg.Any<IReadOnlyCollection<string>>(), "en", Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, ReferencedPost> { ["9"] = new("Parliament passes the budget", "/en/news/budget", Kind: "post.news") });
        var kind = new FieldVersionInfo("post.news", 1, "NewsArticle", [new FieldValueInfo("related", "Related", "Reference", false, true, null)], []);

        var found = await Workbench(fields, posts).ReferencesAsync(Json(new { content = new { related = new { key = "9", text = "a" } } }),
            new PostFields(kind, new Dictionary<string, FieldVersionInfo>()), "en", TestContext.Current.CancellationToken);

        found["9"].ShouldBe(new ReferencedPost("Parliament passes the budget", "/en/news/budget", Kind: "post.news"));
    }

    private static DesignWorkbench Workbench(IFieldsApi fields, IContentApi? posts) =>
        new(fields, Substitute.For<IReadRepository<soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate.BlockTemplate>>(),
            Microsoft.Extensions.Options.Options.Create(Bench.Options), Bench.Renderer(), Substitute.For<soft.square.net.WebApi.Contracts.Tenancy.ITenantContext>(),
            Substitute.For<ITermsApi>(), posts);
}
