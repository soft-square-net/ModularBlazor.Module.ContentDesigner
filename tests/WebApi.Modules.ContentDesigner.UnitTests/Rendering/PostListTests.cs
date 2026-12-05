using Microsoft.Extensions.Caching.Memory;
using soft.square.net.ContentDesigner.Rendering.Amp;
using soft.square.net.ContentDesigner.Rendering.Model;
using Ardalis.Specification;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Rendering;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Rendering;

/// <summary>
/// V2: the post list block (<c>block.posts</c>) shows other posts in a list display, in the page's view (the AMP view on
/// AMP pages), from Content's public lists, and what it shows is part of the page's cache key.
/// </summary>
public class PostListTests
{
    private const string WebItem =
        "<div data-df-field=\"post.news\" data-df-display=\"card\"><a href=\"https://news.example/en/news/a\"><img src=\"/i/a.jpg\" alt=\"A\" width=\"1280\" height=\"720\"><h3>First</h3></a></div>";

    private const string AmpItem =
        "<div data-df-field=\"post.news\" data-df-display=\"card\"><a href=\"https://news.example/en/news/a\"><amp-img src=\"/i/a.jpg\" alt=\"A\" width=\"1280\" height=\"720\" layout=\"responsive\"></amp-img><h3>First</h3></a></div>";

    private const string WithdrawnItem =
        "<div data-df-field=\"post.news\"><amp-layout layout=\"responsive\" width=\"1200\" height=\"675\" role=\"img\" aria-label=\"Image withdrawn\" data-df-withdrawn=\"legal\"><div aria-hidden=\"true\">Image withdrawn</div></amp-layout></div>";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static RenderDocument Document(object values, string culture = "en", RenderPostList? list = null) =>
        new("post.news", culture, "Front", Json(new { }),
            [new RenderBlock("c1", "n1", "block.posts", 1, Json(values), Json(new { }))],
            RenderDocument.DirectionOf(culture), CanonicalUrl: "https://news.example/news/front",
            PostLists: list is null ? null : new Dictionary<string, RenderPostList> { ["c1"] = list });

    private static RenderDesign Design()
    {
        var view = new RenderView([new RenderRegion("main", "Section")], [new RenderPlacement("content:c1", "main", 0)]);
        return new RenderDesign(view, view, view, view);
    }

    private static async Task<string> Body(RenderDocument document, bool amp)
    {
        var renderer = Bench.Renderer();
        var page = amp ? await renderer.AmpAsync(document, Design(), new RenderSettings()) : await renderer.CanonicalAsync(document, Design(), new RenderSettings());
        if (amp) page.AmpIssues.ShouldBeEmpty(string.Join("; ", page.AmpIssues.Select(i => i.Message)));
        var start = page.Html.IndexOf("<article", StringComparison.Ordinal);
        return page.Html[start..page.Html.IndexOf("</body>", StringComparison.Ordinal)];
    }

    private static RenderPostList List(bool amp, params string?[] html) =>
        new("card", 3, [.. html.Select((h, i) => new RenderPostItem(i == 0 ? "First" : "Second <b>", $"https://news.example/en/news/{i}", "Short.", h))], amp);

    /// <summary>The block's own markup: from its opening tag to the end of its section.</summary>
    private static string Block(string body)
    {
        var start = body.LastIndexOf('<', body.IndexOf("data-mb-block=\"block.posts\"", StringComparison.Ordinal));
        var end = body.IndexOf("</section>", body.IndexOf("</ul>", start, StringComparison.Ordinal), StringComparison.Ordinal) + "</section>".Length;
        return System.Text.RegularExpressions.Regex.Replace(body[start..end], @">\s+<", "><").Trim();
    }

    [Fact]
    public async Task TheWebPageShowsEachPostsHtmlInAListUnderItsHeading()
    {
        var block = Block(await Body(Document(new { source = "latest", heading = "More news" }, list: List(false, WebItem, null)), amp: false));

        block.ShouldStartWith("<section data-mb-block=\"block.posts\"");
        block.ShouldContain("aria-labelledby=\"cd-posts-c1\"><h2 id=\"cd-posts-c1\">More news</h2>");
        block.ShouldContain("<ul data-cd-posts=\"card\" style=\"list-style:none;margin:0;padding:0;display:grid;");
        block.ShouldContain($"<li>{WebItem}</li>");
        // A post without HTML: its title (a heading under the block's) and summary, encoded.
        block.ShouldContain("<li><h3><a href=\"https://news.example/en/news/1\">Second &lt;b&gt;</a></h3><p>Short.</p></li></ul></section>");
    }

    [Fact]
    public async Task ARightToLeftPageWithoutAHeadingNamesTheListInArabic()
    {
        var block = Block(await Body(Document(new { source = "latest" }, "ar", List(false, WebItem)), amp: false));

        block.ShouldContain("aria-label=\"&#x645;&#x646;&#x634;&#x648;&#x631;&#x627;&#x62A;\"");
        block.ShouldNotContain("aria-labelledby");
        block.ShouldNotContain("<h2");
    }

    [Fact]
    public async Task TheAmpPageTakesAmpHtmlWithoutStyleAttributes()
    {
        var body = await Body(Document(new { source = "latest", heading = "More news" }, list: List(true, AmpItem, WithdrawnItem)), amp: true);
        var block = Block(body);

        block.ShouldContain($"<ul data-cd-posts=\"card\"><li>{AmpItem}</li><li>{WithdrawnItem}</li></ul>");
        block.ShouldNotContain("style=");
        block.ShouldNotContain("<img");
        AmpStyles.Css.ShouldContain("[data-cd-posts=card]");
        AmpStyles.Css.ShouldContain("amp-layout[data-df-withdrawn]>div");
    }

    [Theory]
    [InlineData(true, WebItem)] // says it is AMP, but breaks a rule
    [InlineData(false, AmpItem)] // the tenant's AMP is off: Content did not write AMP markup
    public async Task TheAmpPageNeverTakesOtherHtmlButLinksThePost(bool amp, string html)
    {
        var block = Block(await Body(Document(new { source = "latest" }, list: List(amp, html)), amp: true));

        block.ShouldContain("<li><h3><a href=\"https://news.example/en/news/0\">First</a></h3><p>Short.</p></li>");
        block.ShouldNotContain("data-df-field");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEmptyListDrawsNothing(bool amp)
    {
        var body = await Body(Document(new { source = "tag", heading = "Nothing yet" }, list: List(amp)), amp);

        body.ShouldNotContain("block.posts");
        body.ShouldNotContain("Nothing yet");
    }

    [Theory]
    [InlineData("en", "Post list: of a section, shown as teaser")]
    [InlineData("ar", "قائمة منشورات: من قسم، بعرض teaser")]
    public async Task WhereThePostsAreNotReadTheBlockSaysWhatItLists(string culture, string text)
    {
        var body = await Body(Document(new { source = "section", display = "teaser" }, culture), amp: false);

        System.Net.WebUtility.HtmlDecode(body).ShouldContain(text);
    }

    private static JsonElement FrontDocument(params object[] blocks) => Json(new
    {
        schemaId = "post.news", schemaVersion = 2, content = new { headline = "Front" }, style = new { },
        children = new[]
        {
            new
            {
                nodeId = "body", schemaId = "block.body", schemaVersion = 1, content = new { }, style = new { },
                children = blocks.Select((values, i) => new { nodeId = $"n{i}", schemaId = "block.posts", schemaVersion = 1, content = values, style = new { }, children = Array.Empty<object>() })
            }
        }
    });

    private static IContentApi Content(Func<PostListAsk, PublicPosts?> answer)
    {
        var content = Substitute.For<IContentApi>();
        content.ListPublishedAsync(Arg.Any<PostListAsk>(), Arg.Any<CancellationToken>()).Returns(call => answer(call.Arg<PostListAsk>()));
        return content;
    }

    private static PublicPosts Posts(params string[] ids) =>
        new([.. ids.Select(id => new PublicPost(id, "Title " + id, null, "/en/news/" + id, "<div>" + id + "</div>"))]);

    [Fact]
    public async Task EachBlockAsksForItsSourceDisplayAndViewAndLeavesThePageItselfOut()
    {
        List<PostListAsk> asked = [];
        var content = Content(ask => { asked.Add(ask); return Posts("front", "a", "b", "c"); });
        var document = FrontDocument(
            new { source = "latest", count = 2, heading = "Latest" },
            new { source = "section", section = "12", display = "list-item" },
            new { source = "tag", tag = "34", display = "No such!" },
            new { source = "post", post = "a", display = "teaser" },
            new { source = "post", post = "front" }, // the page itself
            new { source = "section" }); // names nothing

        var lists = await Bench.Workbench(content: content).PostListsAsync(document, new Dictionary<string, string>(), "front", "ar", amp: false, Ct);

        asked.ShouldBe([
            new PostListAsk("ar", "latest", null, "card", null, 3, 3),
            new PostListAsk("ar", "section", "12", "list-item", null, 6, 2),
            new PostListAsk("ar", "tag", "34", "card", null, 6, 2),
            new PostListAsk("ar", "post", "a", "teaser", null, 1, 2)
        ]);
        lists["n0"].Items.Select(i => i.Title).ShouldBe(["Title a", "Title b"]);
        lists["n0"].Items[0].Url.ShouldBe("https://news.example/en/news/a");
        lists["n4"].Items.ShouldBeEmpty();
        lists["n5"].Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task TheAmpPageAsksForTheAmpView()
    {
        List<PostListAsk> asked = [];
        var content = Content(ask => { asked.Add(ask); return null; });

        var lists = await Bench.Workbench(content: content).PostListsAsync(FrontDocument(new { source = "latest" }),
            new Dictionary<string, string>(), "front", "en", amp: true, Ct);

        asked.ShouldHaveSingleItem().Device.ShouldBe("amp");
        lists["n0"].Items.ShouldBeEmpty(); // not found: nothing, not an error
    }

    [Fact]
    public async Task AListContentRefusesIsEmptyAndTheOthersStillShow()
    {
        var content = Content(ask => ask.Source == "section" ? throw new ExternalApiException("Content", 400, "no such term") : Posts("a"));

        var lists = await Bench.Workbench(content: content).PostListsAsync(
            FrontDocument(new { source = "section", section = "x" }, new { source = "latest" }), new Dictionary<string, string>(), "front", "en", amp: false, Ct);

        lists["n0"].Items.ShouldBeEmpty();
        lists["n1"].Items.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task ThePublishedPageIsCachedByWhatItsListsShow()
    {
        var ct = TestContext.Current.CancellationToken;
        var titles = "a";
        var content = Content(ask => Posts(titles) with { Amp = ask.Device == "amp" });
        var document = Json(new
        {
            schemaId = "post.news", schemaVersion = 2, content = new { headline = "Front" }, style = new { },
            children = new[] { new { nodeId = "n0", schemaId = "block.posts", schemaVersion = 1, content = new { source = "latest" }, style = new { }, children = Array.Empty<object>() } }
        });
        content.GetPublishedAsync("front", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new PublishedPost(7, "front", "/news/front", "Front", TestClock.Start, "post.news", 2, document, ["en"]));
        var view = new ViewDesign([new Region("main", RegionKind.Section)], [new Placement("content:n0", "main")]);
        var design = PostDesign.Create(7, "front", "post.news", 2, new DesignViews(view, ViewDesign.Inherit(ViewKind.Mobile),
            ViewDesign.Inherit(ViewKind.Mobile), ViewDesign.Inherit(ViewKind.Mobile)), null, "desk", TestClock.Start);
        design.Publish(new Dictionary<string, int>(), new Dictionary<string, string>(), "desk", TestClock.Start);
        var designs = Substitute.For<IReadRepository<PostDesign>>();
        designs.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns(design);
        var handler = new RenderPublishedHandler(designs, content, Bench.Workbench(content: content), new MemoryCache(new MemoryCacheOptions()),
            Substitute.For<ITenantContext>(), Microsoft.Extensions.Options.Options.Create(Bench.Options));

        async Task<string> Page(bool amp = false) => (await handler.Handle(new RenderPublishedQuery("front", amp), ct)).Value.Html;

        (await Page()).ShouldContain("<div>a</div>");
        titles = "b"; // another post is newest now: the page shows it though the design and the front did not change
        (await Page()).ShouldContain("<div>b</div>");
        (await Page(amp: true)).ShouldContain("data-cd-posts=\"card\"");
        await content.Received().ListPublishedAsync(Arg.Is<PostListAsk>(a => a.Device == "amp"), Arg.Any<CancellationToken>());
    }
}
