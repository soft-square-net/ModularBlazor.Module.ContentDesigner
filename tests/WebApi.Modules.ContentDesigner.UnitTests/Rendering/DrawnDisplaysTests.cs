using System.Text.RegularExpressions;
using Ardalis.Specification;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using soft.square.net.DynamicFields.Rendering;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.SettingsAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Rendering;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Rendering;

/// <summary>
/// Views on published pages, phase 3: with the tenant's setting on, the public page draws its blocks through the displays
/// kept with the design; with it off, or for a design published without them, it is the page it was.
/// </summary>
public partial class DrawnDisplaysTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Withdrawn = """{ "withdrawn": { "reason": "rights", "at": "2026-11-21T09:00:00Z" }, "itemId": "asset-9", "width": 1200, "height": 800 }""";

    // ---- The post: a lead image placed by name, a pulled image, and the body tree ----

    private static JsonElement Document(string language, string extra = "") => JsonDocument.Parse($$"""
    {
      "schemaId": "post.news", "schemaVersion": 2,
      "content": { "headline": "{{(language == "ar" ? "اليوم الأخير" : "Final day")}}", "description": "D", "image": "asset-hero", "author": "Mona", "datePublished": "2026-11-20T09:00:00Z" },
      "style": {},
      "children": [
        { "nodeId": "n-lead", "schemaId": "block.image", "schemaVersion": 1, "style": { "width": "wide" }, "children": [],
          "content": { "image": "asset-1", "alt": "{{(language == "ar" ? "المسرح" : "The stage")}}", "caption": "{{(language == "ar" ? "المسرح الرئيسي" : "The main stage")}}" } },
        { "nodeId": "n-pulled", "schemaId": "block.image", "schemaVersion": 1, "content": { "image": {{Withdrawn}}, "alt": "Gone" }, "style": {}, "children": [] },
        { "nodeId": "n-body", "schemaId": "block.body", "schemaVersion": 1, "content": {}, "style": {}, "children": [
          { "nodeId": "n-h", "schemaId": "block.heading", "schemaVersion": 1, "content": { "text": "{{(language == "ar" ? "الصباح" : "The morning")}}" }, "style": { "level": "h2" }, "children": [] },
          { "nodeId": "n-p", "schemaId": "block.paragraph", "schemaVersion": 1, "content": { "text": "<p>{{(language == "ar" ? "فُتحت الأبواب" : "Doors opened")}}</p>" }, "style": {}, "children": [] },
          { "nodeId": "n-in", "schemaId": "block.image", "schemaVersion": 1, "content": { "image": {{Withdrawn}}, "alt": "Gone too" }, "style": {}, "children": [] },
          { "nodeId": "n-v", "schemaId": "block.video", "schemaVersion": 1, "content": { "video": "asset-v", "title": "Clip" }, "style": {}, "children": [] }{{extra}}
        ] }
      ]
    }
    """).RootElement.Clone();

    private static readonly Dictionary<string, string> Nodes = new() { ["lead"] = "n-lead", ["pulled"] = "n-pulled", ["tree"] = "n-body" };

    private static RenderProperty Value(string key, PropertyKind kind, bool required = false, string? schema = null) => new(key, key, kind, SchemaProperty: schema, Required: required);

    private static readonly RenderField[] Fields =
    [
        new("post.news", 2, "News", "NewsArticle", [Value("headline", PropertyKind.Text, true, "headline")]),
        new("block.body", 1, "Body", "WebPageElement", [], [new RenderChildRule("block.*")]),
        new("block.heading", 1, "Heading", "WebPageElement", [Value("text", PropertyKind.Text, true, "headline")]),
        new("block.paragraph", 1, "Paragraph", "WebPageElement", [Value("text", PropertyKind.RichText, true, "text")]),
        new("block.image", 1, "Image", "ImageObject", [Value("image", PropertyKind.Asset, true, "contentUrl"), Value("alt", PropertyKind.Text, true, "description"), Value("caption", PropertyKind.Text, false, "caption")]),
        new("block.video", 1, "Video", "VideoObject", [Value("video", PropertyKind.Asset, true, "contentUrl"), Value("title", PropertyKind.Text, false, "name")]),
        new("block.posts", 1, "Posts", "ItemList", [Value("source", PropertyKind.Text)])
    ];

    private static DisplayNode Stack(string id, params DisplayNode[] nodes) => new() { Kind = NodeKinds.Stack, Id = id, Nodes = nodes };
    private static DisplayNode Show(string id, string property, string shownAs) => new() { Kind = NodeKinds.Value, Id = id, Property = property, As = shownAs };

    private static PublishedDisplay Keep(string field, string key, DisplayNode tree, DisplayNode? mobile = null, DisplayNode? desktop = null) =>
        new(field, key, [1], JsonSerializer.SerializeToElement(new ResolvedDisplay(key, 1, null, null, new DisplayTrees(tree, mobile, null, desktop)), RenderJson.Options));

    private static DisplayNode Figure => Stack("fig", Show("img", "image", "image"), Show("cap", "caption", "text"));

    private static PublishedDisplay[] Kept(DisplayNode? imageMobile = null) =>
    [
        Keep("block.image", "default", Figure, imageMobile),
        Keep("block.image", "overlay", Stack("over", Show("cap", "caption", "text"), Show("img", "image", "image"))),
        Keep("block.heading", "default", Stack("h", Show("t", "text", "heading"))),
        Keep("block.paragraph", "default", Stack("p", Show("t", "text", "rich"))),
        Keep("block.video", "default", Stack("v", Show("player", "video", "video-player")))
    ];

    private static DesignViews Design(Func<Placement, Placement>? lead = null, Func<Placement, Placement>? desktop = null)
    {
        ViewDesign View(Func<Placement, Placement>? change) => new([new Region("page", RegionKind.Section)],
        [
            new Placement("prop:headline", "page", 0),
            (change ?? (p => p))((lead ?? (p => p))(new Placement("content:lead", "page", 1))),
            new Placement("content:pulled", "page", 2),
            new Placement("body", "page", 3)
        ]);
        return new DesignViews(View(null), ViewDesign.Inherit(ViewKind.Mobile), desktop is null ? ViewDesign.Inherit(ViewKind.Mobile) : View(desktop), ViewDesign.Inherit(ViewKind.Mobile));
    }

    // ---- The public page ----

    private bool? _on = true;
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());

    private DesignWorkbench Workbench(IDisplaysApi? displays = null, IFieldsApi? fields = null, IContentApi? content = null)
    {
        var templates = Substitute.For<IReadRepository<BlockTemplate>>();
        templates.ListAsync(Arg.Any<ISpecification<BlockTemplate>>(), Arg.Any<CancellationToken>()).Returns([]);
        var settings = Substitute.For<IReadRepository<StudioSettings>>();
        settings.FirstOrDefaultAsync(Arg.Any<ISpecification<StudioSettings>>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            if (_on is not { } on) return null; // a tenant that never set anything
            var row = StudioSettings.Create(NewStudioModes.Off, "admin", TestClock.Start);
            row.SetDrawDisplays(on, "admin", TestClock.Start);
            return row;
        });
        return new DesignWorkbench(fields ?? Bench.Fields(), templates, Options.Create(Bench.Options), Bench.Renderer(), Bench.Tenant(), Bench.Terms(), content,
            displays: displays, settings: settings);
    }

    private async Task<RenderedHtml> PageAsync(DesignViews? views = null, IReadOnlyList<PublishedDisplay>? kept = null, string language = "en", string? view = null,
        bool amp = false, bool old = false, string extra = "")
    {
        var content = Substitute.For<IContentApi>();
        content.GetPublishedAsync("pub-7", Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(new PublishedPost(7, "pub-7", Samples.Permalink, "Final day",
            TestClock.Start, "post.news", 2, Document(language, extra), [language], CanonicalPath: Samples.SitePath));
        content.ListPublishedAsync(Arg.Any<PostListAsk>(), Arg.Any<CancellationToken>())
            .Returns(new PublicPosts([new PublicPost("other", "Listed post", null, "/en/news/other", "<div>Listed post</div>")]));
        var design = PostDesign.Create(7, "pub-7", "post.news", 2, views ?? Design(), null, "editor-1", TestClock.Start);
        design.Publish(Nodes.Keys.ToDictionary(k => k, _ => 1), Nodes, "desk", TestClock.Start,
            [.. Fields.Select(f => JsonSerializer.SerializeToElement(f, RenderJson.Options))], old ? null : kept ?? Kept());
        var designs = Substitute.For<IReadRepository<PostDesign>>();
        designs.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns(design);
        var handler = new RenderPublishedHandler(designs, content, Workbench(content: content), _cache, Bench.Tenant(), Options.Create(Bench.Options));
        return (await handler.Handle(new RenderPublishedQuery("pub-7", amp, language, view), Ct)).Value;
    }

    private static string HeadOf(string html) => html[..html.IndexOf("</head>", StringComparison.Ordinal)];

    [Theory]
    [InlineData("en")]
    [InlineData("ar")]
    public async Task The_page_matches_its_golden_file(string language) =>
        DesignedBodyTests.Golden($"drawn-displays.{language}", DesignedBodyTests.BodyOf((await PageAsync(language: language)).Html));

    [Theory]
    [InlineData("en")]
    [InlineData("ar")]
    public async Task The_head_the_headings_and_the_images_are_those_of_the_block_renderers(string language)
    {
        var drawn = await PageAsync(language: language);
        _on = false;
        var before = await PageAsync(language: language);

        drawn.Html.ShouldContain("data-df-display=\"default\"");
        before.Html.ShouldNotContain("data-df-display");
        HeadOf(drawn.Html).ShouldBe(HeadOf(before.Html));
        HeadOf(drawn.Html).ShouldContain("application/ld+json");
        Headings(drawn.Html).ShouldBe(Headings(before.Html));
        Images(drawn.Html).ShouldBe(Images(before.Html));
        drawn.Outputs.ShouldBe(["responsive"]);
    }

    [Fact]
    public async Task A_heading_in_the_body_keeps_the_level_its_block_says()
    {
        const string sub = """, { "nodeId": "n-h3", "schemaId": "block.heading", "schemaVersion": 1, "content": { "text": "Later" }, "style": { "level": "h3" }, "children": [] }""";

        Headings((await PageAsync(extra: sub)).Html).ShouldBe(["h1:Final day", "h2:The morning", "h3:Later"]);
        // Through DynamicFields' starter display too, where the tenant has none for headings.
        Headings((await PageAsync(kept: [], extra: sub)).Html).ShouldBe(["h1:Final day", "h2:The morning", "h3:Later"]);
    }

    [Theory]
    [InlineData(false)] // the tenant's own display
    [InlineData(true)] // DynamicFields' starter display
    public async Task A_videos_title_is_a_heading_below_the_sections_as_on_the_canvas(bool starter)
    {
        PublishedDisplay[] kept = starter ? [] : [.. Kept().Where(d => d.Field != "block.video"),
            Keep("block.video", "default", Stack("v", Show("title", "title", "heading"), Show("player", "video", "video-player")))];

        Headings((await PageAsync(kept: kept)).Html).ShouldBe(["h1:Final day", "h2:The morning", "h3:Clip"]);
    }

    private static string[] Headings(string html) => [.. HeadingTag().Matches(html).Select(m => m.Groups[1].Value + ":" + TagPattern().Replace(m.Groups[2].Value, "").Trim())];

    /// <summary>Each picture's address and alternative text.</summary>
    private static string[] Images(string html) =>
        [.. ImageTag().Matches(html).Select(m => SrcOf().Match(m.Value).Groups[1].Value + "|" + AltOf().Match(m.Value).Groups[1].Value)];

    [Fact]
    public async Task A_withdrawn_file_still_shows_its_box_placed_by_name_or_in_the_body()
    {
        var html = (await PageAsync()).Html;
        Regex.Count(html, ">Image withdrawn<").ShouldBe(2);
        html.ShouldNotContain("asset-9");
    }

    [Fact]
    public async Task A_video_is_in_the_player_with_its_plain_video_inside()
    {
        var html = (await PageAsync()).Html;
        html.ShouldContain("data-mud=\"video\"");
        html.ShouldContain("/asset-v/");
        html.ShouldContain("data-mud-fallback");
    }

    [Fact]
    public async Task Off_or_never_set_or_published_before_it_is_the_page_it_was()
    {
        var old = await PageAsync(old: true);
        _on = null;
        var never = await PageAsync();
        _on = false;
        var off = await PageAsync();

        old.Html.ShouldNotContain("data-df-display");
        never.Html.ShouldBe(old.Html);
        off.Html.ShouldBe(old.Html);
        off.Outputs.ShouldBe(["responsive"]);
    }

    [Fact]
    public async Task Turning_it_off_changes_the_next_page_though_the_last_one_is_cached()
    {
        (await PageAsync()).Html.ShouldContain("data-df-display");
        _on = false;
        (await PageAsync()).Html.ShouldNotContain("data-df-display");
    }

    [Fact]
    public async Task The_AMP_page_keeps_its_renderers()
    {
        var drawn = (await PageAsync(amp: true)).Html;
        _on = false;
        drawn.ShouldBe((await PageAsync(amp: true)).Html);
    }

    [Fact]
    public async Task A_display_with_a_tree_for_phones_gives_the_post_a_page_per_view()
    {
        var kept = Kept(imageMobile: Stack("phone", Show("img", "image", "image")));

        var mobile = await PageAsync(kept: kept, view: "mobile");
        var desktop = await PageAsync(kept: kept, view: "desktop");
        var none = await PageAsync(kept: kept);

        mobile.Outputs.ShouldBe(["mobile", "tablet"]); // the desktop shows what the tablet does
        mobile.Html.ShouldNotContain("The main stage");
        desktop.Html.ShouldContain("The main stage");
        none.Html.ShouldBe(mobile.Html);
        HeadOf(desktop.Html).ShouldBe(HeadOf(mobile.Html));
    }

    [Fact]
    public async Task A_tree_for_phones_of_a_block_inside_the_body_counts_too()
    {
        PublishedDisplay[] kept = [.. Kept().Where(d => d.Field != "block.heading"),
            Keep("block.heading", "default", Stack("h", Show("t", "text", "heading")), mobile: Stack("phone", Show("t", "text", "badge")))];

        (await PageAsync(kept: kept)).Outputs.ShouldBe(["mobile", "tablet"]);
    }

    [Fact]
    public async Task Another_display_on_the_desktop_gives_it_its_own_page()
    {
        var views = Design(desktop: p => p with { Display = "overlay" });

        var desktop = await PageAsync(views, view: "desktop");
        desktop.Outputs.ShouldBe(["mobile", "desktop"]);
        desktop.Html.ShouldContain("data-df-id=\"over\"");
        (await PageAsync(views, view: "tablet")).Html.ShouldNotContain("data-df-id=\"over\"");
    }

    [Fact]
    public async Task A_node_hidden_in_one_view_is_left_out_of_that_views_page_alone()
    {
        var views = Design(desktop: p => p with { Nodes = [new NodeOverride("cap", Hidden: true)] });

        var desktop = await PageAsync(views, view: "desktop");
        desktop.Outputs.ShouldBe(["mobile", "desktop"]);
        desktop.Html.ShouldNotContain("The main stage");
        (await PageAsync(views, view: "mobile")).Html.ShouldContain("The main stage");
    }

    [Fact]
    public async Task A_nodes_tokens_are_on_the_display_per_breakpoint_on_the_one_page()
    {
        var views = Design(p => p with { Nodes = [new NodeOverride("cap", Samples.Tokens(("tone", "muted")))] },
            desktop: p => p with { Nodes = [new NodeOverride("cap", Samples.Tokens(("tone", "accent")))] });

        var page = await PageAsync(views);
        page.Outputs.ShouldBe(["responsive"]);
        var caption = Regex.Match(page.Html, "<[^>]*data-df-id=\"cap\"[^>]*>").Value;
        caption.ShouldContain("data-mb-tone=\"muted\"");
        caption.ShouldContain("data-mb-tone-lg=\"accent\"");
    }

    [Fact]
    public async Task A_body_with_a_list_of_posts_keeps_the_list_and_shows_its_other_blocks_through_their_displays()
    {
        const string posts = """, { "nodeId": "n-posts", "schemaId": "block.posts", "schemaVersion": 1, "content": { "source": "latest" }, "style": {}, "children": [] }""";

        var html = (await PageAsync(extra: posts)).Html;
        var drawn = html[html.IndexOf("data-mb-block=\"block.body\"", StringComparison.Ordinal)..];
        drawn.ShouldNotContain("latest");
        drawn.ShouldContain("Listed post");
        drawn.ShouldContain("data-df-field=\"block.paragraph\"");
    }

    [Fact]
    public async Task A_display_this_server_cannot_draw_whole_is_not_used()
    {
        var kept = Kept().Where(d => d.Field != "block.image")
            .Append(Keep("block.image", "default", Stack("x", new DisplayNode { Kind = "acme-carousel", Property = "image" }))).ToArray();

        var html = (await PageAsync(kept: kept)).Html;
        html.ShouldNotContain("data-df-field=\"block.image\" data-df-display=\"default\"");
        html.ShouldContain("asset-1");
    }

    // ---- The checks and the publish event ----

    private static IDisplaysApi Displays(params PublishedDisplay[] has)
    {
        var api = Substitute.For<IDisplaysApi>();
        api.ReadAsync(Arg.Any<IReadOnlyCollection<DisplayRef>>(), Arg.Any<CancellationToken>()).Returns(call => call.Arg<IReadOnlyCollection<DisplayRef>>()
            .Select(r => (r, d: has.FirstOrDefault(h => h.Field == r.Field && h.Key == r.Key))).Where(x => x.d is not null)
            .ToDictionary(x => x.r, x => x.d!.Display.Deserialize<ResolvedDisplay>(RenderJson.Options)));
        return api;
    }

    private static IFieldsApi DrawnFields()
    {
        var api = Bench.Fields();
        api.GetRenderFieldAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(c => Fields.FirstOrDefault(f => f.Key == c.ArgAt<string>(0)));
        return api;
    }

    private static ContentPost Post() => Samples.Post() with
    {
        Document = Document("en"),
        Contents = [.. Nodes.Select((n, i) => new PostContentInfo(n.Key, n.Value, n.Key == "tree" ? "block.body" : "block.image", 1, i, false, 1, 1, null, "accepted"))]
    };

    [Fact]
    public async Task The_check_reads_the_drawn_page()
    {
        async Task<IReadOnlyList<DesignProblem>> Check(params PublishedDisplay[] has) =>
            [.. (await Workbench(Displays(has), DrawnFields()).CheckAsync(Design(), 2, Post(), null, "en", Ct)).Where(p => p.Code == DesignWorkbench.DisplayCode)];

        (await Check(Kept())).ShouldBeEmpty();

        var left = (await Check(Keep("block.image", "default", Stack("s", Show("cap", "caption", "text"))))).ShouldHaveSingleItem();
        left.Severity.ShouldBe(ProblemSeverity.Warning);
        left.NodeId.ShouldBe("n-lead");

        var unknown = (await Check(Keep("block.image", "default", Stack("s", new DisplayNode { Kind = "acme-carousel" })))).ShouldHaveSingleItem();
        unknown.Severity.ShouldBe(ProblemSeverity.Error);
        unknown.Message.ShouldContain("acme-carousel");

        _on = false;
        (await Check(Keep("block.image", "default", Stack("s", new DisplayNode { Kind = "acme-carousel" })))).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_publish_event_counts_the_pages_the_displays_give()
    {
        var fields = Fields.Select(f => JsonSerializer.SerializeToElement(f, RenderJson.Options)).ToList();
        var kept = Kept(imageMobile: Stack("phone", Show("img", "image", "image")));

        (await Workbench().OutputsAsync(Design(), Post(), fields, kept, Ct)).ShouldBe(["mobile", "tablet"]);
        (await Workbench().OutputsAsync(Design(), Post(), fields, null, Ct)).ShouldBe(["responsive"]);
        _on = false;
        (await Workbench().OutputsAsync(Design(), Post(), fields, kept, Ct)).ShouldBe(["responsive"]);
    }

    [GeneratedRegex("<(h[1-6])[^>]*>(.*?)</h[1-6]>", RegexOptions.Singleline)]
    private static partial Regex HeadingTag();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex TagPattern();

    [GeneratedRegex("<img [^>]*>")]
    private static partial Regex ImageTag();

    [GeneratedRegex(" src=\"([^\"]*)\"")]
    private static partial Regex SrcOf();

    [GeneratedRegex(" alt=\"([^\"]*)\"")]
    private static partial Regex AltOf();
}
