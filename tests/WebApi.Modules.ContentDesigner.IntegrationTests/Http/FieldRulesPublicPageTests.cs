using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ardalis.Result;
using Ardalis.Specification;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using soft.square.net.ContentDesigner.Rendering;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Http;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Events;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Rendering;

namespace soft.square.net.WebApi.Modules.ContentDesigner.IntegrationTests.Http;

/// <summary>
/// DynamicFields' "show when" rules on a designed public page, when this module cannot read the field versions while a
/// reader asks for the page: DynamicFields is down, or the reader is anonymous and no service client is configured. An
/// editor published the design while DynamicFields answered. Over the real clients; DynamicFields and the identity
/// server are a fake HTTP handler, and Content serves the values as they are stored.
/// </summary>
public partial class FieldRulesPublicPageTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Headline = "The Cairo derby";
    private const string Venue = "Cairo International Stadium";

    // Shown only once the match has finished: the post's own score and summary, and a content's score. The summary is
    // placed nowhere in the body, so only the head can carry it.
    private const string PostScore = "Ahly three, Zamalek two";
    private const string PostSummary = "Ahly took the derby in the last minute";
    private const string ContentScore = "Salah scored after the break";

    public enum Trouble
    {
        /// <summary>A service client is configured; DynamicFields does not take the connection.</summary>
        Unreachable,
        /// <summary>A service client is configured; DynamicFields answers 503.</summary>
        Failing,
        /// <summary>No service client is configured: DynamicFields answers the anonymous call with 401.</summary>
        NoServiceClient
    }

    public static TheoryData<Trouble, bool> Troubles()
    {
        var data = new TheoryData<Trouble, bool>();
        foreach (var trouble in Enum.GetValues<Trouble>())
        {
            data.Add(trouble, false);
            data.Add(trouble, true); // AMP
        }
        return data;
    }

    /// <summary>DynamicFields and the identity server.</summary>
    private sealed class Services(bool rules, bool headlineRule = false) : HttpMessageHandler, IHttpClientFactory
    {
        public Func<HttpRequestMessage, HttpResponseMessage?>? Instead { get; set; }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        private string Rule => rules
            ? ""","rules":{"visibleWhen":{"match":"All","tests":[{"key":"finished","op":"Is","to":["true"]}]}}"""
            : "";

        private string Kind => """
            {"field":{"key":"post.news","version":2,"title":"News","schemaType":"NewsArticle","canBeRoot":true,"properties":[
              {"key":"headline","label":"Headline","kind":"Text","schemaProperty":"headline"HEADLINE_RULE},
              {"key":"finished","label":"Finished","kind":"Boolean"},
              {"key":"description","label":"Summary","kind":"Text","schemaProperty":"description"RULE},
              {"key":"score","label":"Final score","kind":"Text"RULE}
            ]}}
            """.Replace("HEADLINE_RULE", headlineRule ? Rule : "").Replace("RULE", Rule);

        private string Match => """
            {"field":{"key":"block.match","version":1,"title":"Match","schemaType":"WebPageElement","properties":[
              {"key":"venue","label":"Venue","kind":"Text"},
              {"key":"finished","label":"Finished","kind":"Boolean"},
              {"key":"score","label":"Score","kind":"Text"RULE}
            ]}}
            """.Replace("RULE", Rule);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Instead?.Invoke(request) is { } instead) return instead;
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/connect/token") return Json("""{"access_token":"service-token","expires_in":300}""");
            if (request.Headers.Authorization is null) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            switch (path)
            {
                case "/api/dynamicfields/fields/post.news/versions/2": return Json(Kind);
                case "/api/dynamicfields/fields/post.news/versions/3": return Json(Kind.Replace("\"version\":2", "\"version\":3"));
                case "/api/dynamicfields/fields/block.match/versions/1": return Json(Match);
                case "/api/dynamicfields/fields/block.match/versions/2": return Json(Match.Replace("\"version\":1", "\"version\":2"));
                case "/api/dynamicfields/content/validate": return Json("""{"issues":[],"warnings":[]}""");
                case "/api/dynamicfields/content/jsonld":
                    // Says what it was sent for the description, so a test sees what reached DynamicFields.
                    var sent = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!;
                    var jsonLd = new JsonObject
                    {
                        ["@context"] = "https://schema.org", ["@type"] = "NewsArticle", ["headline"] = Headline,
                        ["datePublished"] = "2026-12-17", ["author"] = "Mona"
                    };
                    if (sent["root"]?["content"]?["description"] is { } description) jsonLd["description"] = description.DeepClone();
                    return Json(new JsonObject { ["jsonLd"] = jsonLd, ["skipped"] = new JsonArray() }.ToJsonString());
                default: return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        private static HttpResponseMessage Json(string body) =>
            new(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
    }

    private static JsonElement Stored(bool finished, int kindVersion = 2, int matchVersion = 1, string headline = Headline)
    {
        using var document = JsonDocument.Parse($$"""
            {
              "schemaId": "post.news", "schemaVersion": {{kindVersion}},
              "content": { "headline": "{{headline}}", "finished": {{(finished ? "true" : "false")}},
                           "description": "{{PostSummary}}", "score": "{{PostScore}}" },
              "style": {},
              "children": [
                { "nodeId": "n-match", "schemaId": "block.match", "schemaVersion": {{matchVersion}},
                  "content": { "venue": "{{Venue}}", "finished": {{(finished ? "true" : "false")}}, "score": "{{ContentScore}}" },
                  "style": {}, "children": [] }
              ]
            }
            """);
        return document.RootElement.Clone();
    }

    private static DesignViews Views()
    {
        IReadOnlyList<Region> regions = [new("main", RegionKind.Section)];
        IReadOnlyList<Placement> placements =
            [new("prop:headline", "main", 0), new("prop:score", "main", 1), new("content:match", "main", 2)];
        return new DesignViews(new ViewDesign(regions, placements),
            ViewDesign.Inherit(ViewKind.Mobile), ViewDesign.Inherit(ViewKind.Mobile), ViewDesign.Inherit(ViewKind.Mobile));
    }

    private static ContentDesignerOptions Settings(bool serviceClient) => new()
    {
        ApiBaseUrl = "http://gateway",
        SiteBaseUrl = "https://news.example",
        ServiceAuthority = serviceClient ? "http://identity" : "",
        ServiceClientId = serviceClient ? "contentdesigner" : "",
        ServiceClientSecret = serviceClient ? "test-secret" : "",
        Studio = new StudioOptions { DefaultCulture = "en" }
    };

    private static ITenantContext Tenant()
    {
        var tenant = Substitute.For<ITenantContext>();
        tenant.TenantId.Returns("acme");
        return tenant;
    }

    /// <summary>DynamicFields' client of one request, with a cache of its own: nothing is left over from another request.</summary>
    private static FieldsApi Fields(Services services, ContentDesignerOptions settings, string? authorization)
    {
        var options = Options.Create(settings);
        var http = new DefaultHttpContext();
        if (authorization is not null) http.Request.Headers.Authorization = authorization;
        var gateway = new Gateway(services.CreateClient("gateway"), new HttpContextAccessor { HttpContext = http }, Tenant(),
            new ServiceTokenSource(services, options), options);
        return new FieldsApi(gateway, new MemoryCache(new MemoryCacheOptions()), Tenant());
    }

    private static DesignWorkbench Workbench(IFieldsApi fields, ContentDesignerOptions settings)
    {
        var templates = Substitute.For<IReadRepository<BlockTemplate>>();
        templates.ListAsync(Arg.Any<ISpecification<BlockTemplate>>(), Arg.Any<CancellationToken>()).Returns([]);
        return new DesignWorkbench(fields, templates, Options.Create(settings),
            new PageRenderer(new ServiceCollection().BuildServiceProvider(), NullLoggerFactory.Instance), Tenant(), Substitute.For<ITermsApi>());
    }

    /// <summary>
    /// An editor publishes the post's design (again, when given the design), while DynamicFields answers: the post's
    /// working copy is <paramref name="document"/>, and readers get <paramref name="live"/> (the same when not given).
    /// </summary>
    private static async Task<PostDesign> PublishAsync(Services services, JsonElement document, PostDesign? design = null, JsonElement? live = null)
    {
        design ??= NewDesign();
        var result = await TryPublishAsync(services, document, design, live);
        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors.Concat(result.ValidationErrors.Select(e => e.ErrorMessage))));
        design.Published.ShouldNotBeNull();
        return design;
    }

    private static PostDesign NewDesign() => PostDesign.Create(7, "pub-7", "post.news", 2, Views(), null, "editor-1", DateTimeOffset.UtcNow);

    private static async Task<Result<PostDesignDto>> TryPublishAsync(Services services, JsonElement document, PostDesign design, JsonElement? live = null,
        Func<IFieldsApi, Task>? before = null)
    {
        var designs = Substitute.For<IRepository<PostDesign>>();
        designs.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns(design);
        var content = Substitute.For<IContentApi>();
        content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(new ContentPost(7, "pub-7", "/api/content/public/pub-7", Headline, "post.news",
            KindVersionOf(document), 3, document, [new PostContentInfo("match", "n-match", "block.match", 1, 0, false, 1, 1, null, "accepted")],
            UrlPrefix: "news", CanonicalPath: "/en/news/the-cairo-derby"));
        content.GetPublishedAsync("pub-7", Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(Published(live ?? document));
        var access = Substitute.For<IAccessScopes>();
        access.UserId.Returns("editor-1");
        access.HasPermissionAsync(default!, default!, default).ReturnsForAnyArgs(Task.FromResult(true));
        access.HasPermissionAsync(default!, default).ReturnsForAnyArgs(Task.FromResult(true));
        var newsRoom = Substitute.For<INewsRoomApi>();
        newsRoom.GetPostProjectsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(PostProjects.Of(NewsRoomAnswer.NotInstalled)));
        var settings = Settings(serviceClient: false);
        var fields = Fields(services, settings, "Bearer editor-token");
        if (before is not null) await before(fields);

        return await new PublishDesignHandler(designs, content, Workbench(fields, settings), access,
                new DesignRights(access, content, Options.Create(settings)), new PublishGate(newsRoom),
                new DesignEvents(Substitute.For<IIntegrationEvents>()), TimeProvider.System)
            .Handle(new PublishDesignCommand(7, design.Version, "en"), Ct);
    }

    /// <summary>
    /// The server has the field versions from earlier work, but not yet as the renderer reads them, and DynamicFields stops
    /// serving them while it still answers everything else.
    /// </summary>
    private static Func<IFieldsApi, Task> VersionsStopAnswering(Services services) => async fields =>
    {
        (await fields.GetFieldVersionAsync("post.news", 2, Ct)).ShouldNotBeNull();
        (await fields.GetFieldVersionAsync("block.match", 1, Ct)).ShouldNotBeNull();
        services.Instead = request => request.RequestUri!.AbsolutePath.Contains("/versions/", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : null;
    };

    private static int KindVersionOf(JsonElement document) => document.GetProperty("schemaVersion").GetInt32();

    private static PublishedPost Published(JsonElement document) =>
        new(7, "pub-7", "/api/content/public/pub-7", Headline, new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero), "post.news", KindVersionOf(document),
            document, ["en"], "post.news", "/en/news/the-cairo-derby")
        {
            OriginalLanguage = "en"
        };

    /// <summary>An anonymous reader asks for the published page, and gets it.</summary>
    private static async Task<string> ReadAsync(PostDesign design, Services services, JsonElement document, bool serviceClient = true, bool amp = false,
        Func<IFieldsApi, Task>? before = null, IMemoryCache? pages = null)
    {
        var result = await AskAsync(design, services, document, serviceClient, amp, before, pages);
        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors));
        return WebUtility.HtmlDecode(result.Value.Html);
    }

    /// <summary>An anonymous reader asks for the published page; <paramref name="pages"/>: the cache of rendered pages.</summary>
    private static async Task<Result<RenderedHtml>> AskAsync(PostDesign design, Services services, JsonElement document, bool serviceClient = true,
        bool amp = false, Func<IFieldsApi, Task>? before = null, IMemoryCache? pages = null)
    {
        var designs = Substitute.For<IReadRepository<PostDesign>>();
        designs.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns(design);
        var content = Substitute.For<IContentApi>();
        content.GetPublishedAsync("pub-7", Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(Published(document));
        var settings = Settings(serviceClient);
        var fields = Fields(services, settings, authorization: null);
        if (before is not null) await before(fields);

        return await new RenderPublishedHandler(designs, content, Workbench(fields, settings),
                pages ?? new MemoryCache(new MemoryCacheOptions()), Tenant(), Options.Create(settings))
            .Handle(new RenderPublishedQuery("pub-7", amp), Ct);
    }

    private static Func<HttpRequestMessage, HttpResponseMessage?>? Make(Trouble trouble) => trouble switch
    {
        Trouble.Unreachable => request => request.RequestUri!.Host == "gateway" ? throw new HttpRequestException("Connection refused") : null,
        Trouble.Failing => request => request.RequestUri!.Host == "gateway" ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : null,
        _ => null
    };

    private static async Task<string> PageAsync(Trouble trouble, bool amp, bool rules = true, bool finished = false)
    {
        var services = new Services(rules);
        var document = Stored(finished);
        var design = await PublishAsync(services, document);
        services.Instead = Make(trouble);
        return await ReadAsync(design, services, document, serviceClient: trouble != Trouble.NoServiceClient, amp);
    }

    [Theory]
    [MemberData(nameof(Troubles))]
    public async Task A_value_a_rule_hides_is_not_in_the_page_body(Trouble trouble, bool amp)
    {
        var html = await PageAsync(trouble, amp);

        html.ShouldContain(Headline);
        html.ShouldContain(Venue);
        html.ShouldNotContain(ContentScore);
        html.ShouldNotContain(PostScore);
    }

    [Theory]
    [MemberData(nameof(Troubles))]
    public async Task A_value_a_rule_hides_is_not_in_the_page_head(Trouble trouble, bool amp)
    {
        var html = await PageAsync(trouble, amp);

        html.ShouldContain($"<title>{Headline}</title>");
        html.ShouldNotContain(PostSummary);
    }

    [Fact]
    public async Task A_value_a_rule_hides_is_not_in_the_JSON_LD_when_only_the_field_versions_cannot_be_read()
    {
        var services = new Services(rules: true);
        var document = Stored(finished: false);
        var design = await PublishAsync(services, document);

        var html = await ReadAsync(design, services, document, before: VersionsStopAnswering(services));

        html.ShouldContain("application/ld+json");
        html.ShouldNotContain(PostSummary);
    }

    [Theory]
    [MemberData(nameof(Troubles))]
    public async Task The_value_is_on_the_page_when_its_rule_holds(Trouble trouble, bool amp)
    {
        var html = await PageAsync(trouble, amp, finished: true);

        html.ShouldContain(PostScore);
        html.ShouldContain(ContentScore);
        html.ShouldContain(PostSummary);
    }

    [Theory]
    [MemberData(nameof(Troubles))]
    public async Task A_page_whose_fields_have_no_rules_is_shown_whole(Trouble trouble, bool amp)
    {
        var html = await PageAsync(trouble, amp, rules: false);

        html.ShouldContain(Headline);
        html.ShouldContain(Venue);
        html.ShouldContain(PostScore);
        html.ShouldContain(ContentScore);
        html.ShouldContain(PostSummary);
    }

    // Content serves the values translated, and the post's title in the post's own language.
    [Theory]
    [InlineData(Headline)]
    [InlineData("ديربي القاهرة")]
    public async Task A_headline_a_rule_hides_does_not_come_back_as_the_posts_title(string served)
    {
        var services = new Services(rules: true, headlineRule: true);
        var design = await PublishAsync(services, Stored(finished: false));
        services.Instead = Make(Trouble.Failing);

        var html = await ReadAsync(design, services, Stored(finished: false, headline: served));

        html.ShouldContain(Venue);
        html.ShouldNotContain(served);
        html.ShouldNotContain(Headline);
    }

    [Fact]
    public async Task A_design_is_not_published_while_the_rules_of_its_fields_cannot_be_read()
    {
        var services = new Services(rules: true);
        var design = NewDesign();

        var result = await TryPublishAsync(services, Stored(finished: false), design, before: VersionsStopAnswering(services));

        result.Status.ShouldBe(ResultStatus.Unavailable);
        result.Errors.ShouldContain("The design cannot be published now: the rules of its fields could not be read. Try again later.");
        design.Published.ShouldBeNull();
    }

    [Fact]
    public async Task A_design_whose_fields_were_kept_before_can_be_published_again_without_them()
    {
        var services = new Services(rules: true);
        var document = Stored(finished: false);
        var design = await PublishAsync(services, document);

        var result = await TryPublishAsync(services, document, design, before: VersionsStopAnswering(services));

        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors.Concat(result.ValidationErrors.Select(e => e.ErrorMessage))));
        design.PublishedFields.ShouldNotBeNull().Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_content_of_a_version_DynamicFields_says_it_does_not_have_shows_as_it_is_stored()
    {
        var services = new Services(rules: true);
        var design = await PublishAsync(services, Stored(finished: false));

        var html = await ReadAsync(design, services, Stored(finished: false, matchVersion: 9));

        html.ShouldContain(Venue);
        html.ShouldContain(ContentScore);
        html.ShouldNotContain(PostScore);
    }

    [Fact]
    public async Task The_rules_of_a_content_nested_as_deep_as_Content_allows_apply()
    {
        // Twelve levels of contents under the post; only the innermost is made with block.match version 1.
        var node = new JsonObject
        {
            ["nodeId"] = "n-12", ["schemaId"] = "block.match", ["schemaVersion"] = 1,
            ["content"] = new JsonObject { ["venue"] = Venue, ["finished"] = false, ["score"] = ContentScore },
            ["style"] = new JsonObject(), ["children"] = new JsonArray()
        };
        for (var level = 11; level >= 1; level--)
            node = new JsonObject
            {
                ["nodeId"] = $"n-{level}", ["schemaId"] = "block.match", ["schemaVersion"] = 2,
                ["content"] = new JsonObject(), ["style"] = new JsonObject(), ["children"] = new JsonArray(node)
            };
        var document = JsonSerializer.SerializeToElement(new JsonObject
        {
            ["schemaId"] = "post.news", ["schemaVersion"] = 2,
            ["content"] = new JsonObject(), ["style"] = new JsonObject(), ["children"] = new JsonArray(node)
        });
        var settings = Settings(serviceClient: true);

        var readers = await Workbench(Fields(new Services(rules: true), settings, authorization: null), settings).ReadersAsync(null, document, Ct);

        var shown = readers.Document.GetRawText();
        shown.ShouldContain(Venue);
        shown.ShouldNotContain(ContentScore);
    }

    [Fact]
    public async Task A_content_made_with_a_version_the_design_does_not_know_is_left_out_until_it_can_be_read()
    {
        var services = new Services(rules: true);
        var design = await PublishAsync(services, Stored(finished: true));
        var moved = Stored(finished: true, matchVersion: 2);
        using var pages = new MemoryCache(new MemoryCacheOptions());

        services.Instead = Make(Trouble.Failing);
        var during = await ReadAsync(design, services, moved, pages: pages);

        during.ShouldContain(Headline);
        during.ShouldContain(PostScore);
        during.ShouldNotContain(Venue);
        during.ShouldNotContain(ContentScore);

        // DynamicFields answers again. The page with values left out was not kept.
        services.Instead = null;
        var after = await ReadAsync(design, services, moved, pages: pages);

        after.ShouldContain(Venue);
        after.ShouldContain(ContentScore);
    }

    [Theory]
    [MemberData(nameof(Troubles))]
    public async Task A_post_moved_to_a_kind_version_the_design_does_not_know_is_not_shown(Trouble trouble, bool amp)
    {
        var services = new Services(rules: true);
        var design = await PublishAsync(services, Stored(finished: false));
        services.Instead = Make(trouble);

        var result = await AskAsync(design, services, Stored(finished: false, kindVersion: 3), serviceClient: trouble != Trouble.NoServiceClient, amp);

        result.Status.ShouldBe(ResultStatus.Unavailable);
    }

    [Fact]
    public async Task It_is_shown_again_as_soon_as_DynamicFields_answers()
    {
        var services = new Services(rules: true);
        var design = await PublishAsync(services, Stored(finished: false));
        var moved = Stored(finished: false, kindVersion: 3);
        using var pages = new MemoryCache(new MemoryCacheOptions());

        services.Instead = Make(Trouble.Unreachable);
        (await AskAsync(design, services, moved, pages: pages)).Status.ShouldBe(ResultStatus.Unavailable);
        services.Instead = null;
        var html = await ReadAsync(design, services, moved, pages: pages);

        html.ShouldContain(Venue);
        html.ShouldNotContain(PostScore);
    }

    [Fact]
    public async Task The_version_readers_still_get_is_kept_when_the_working_copy_has_moved_on()
    {
        var services = new Services(rules: true);
        var live = Stored(finished: false);
        var design = await PublishAsync(services, Stored(finished: false, kindVersion: 3, matchVersion: 2), live: live);
        services.Instead = Make(Trouble.Failing);

        var html = await ReadAsync(design, services, live);

        html.ShouldContain(Headline);
        html.ShouldContain(Venue);
        html.ShouldNotContain(PostScore);
        html.ShouldNotContain(ContentScore);
    }

    [Fact]
    public async Task Publishing_again_adds_the_new_versions_to_the_ones_kept_before()
    {
        var services = new Services(rules: true);
        var before = Stored(finished: false);
        var moved = Stored(finished: false, matchVersion: 2);
        var design = await PublishAsync(services, before);
        await PublishAsync(services, moved, design);
        services.Instead = Make(Trouble.Failing);

        foreach (var document in new[] { before, moved })
        {
            var html = await ReadAsync(design, services, document);
            html.ShouldContain(Venue);
            html.ShouldNotContain(ContentScore);
        }
    }

    [Fact]
    public async Task A_design_published_before_the_versions_were_kept_shows_as_it_did_until_it_is_published_again()
    {
        var services = new Services(rules: true);
        var document = Stored(finished: false);
        var design = PostDesign.Create(7, "pub-7", "post.news", 2, Views(), null, "editor-1", DateTimeOffset.UtcNow);
        design.Publish(new Dictionary<string, int>(), new Dictionary<string, string> { ["match"] = "n-match" }, "editor-1", DateTimeOffset.UtcNow);

        services.Instead = Make(Trouble.Failing);
        var before = await ReadAsync(design, services, document);
        before.ShouldContain(PostScore);
        before.ShouldContain(Venue);

        services.Instead = null;
        await PublishAsync(services, document, design);
        services.Instead = Make(Trouble.Failing);
        var after = await ReadAsync(design, services, document);

        after.ShouldContain(Venue);
        after.ShouldNotContain(PostScore);
        after.ShouldNotContain(ContentScore);
    }
}
