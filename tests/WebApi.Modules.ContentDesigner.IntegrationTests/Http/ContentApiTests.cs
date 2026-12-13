using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Http;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.IntegrationTests.Http;

/// <summary>What the module reads of Content's answers to say where a post is public.</summary>
public class ContentApiTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Content(string body, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler, IHttpClientFactory
    {
        public List<string> Calls { get; } = [];

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls.Add($"{request.Method} {request.RequestUri!.PathAndQuery} {(request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct))}".TrimEnd());
            return new HttpResponseMessage(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
        }
    }

    private static ContentApi Api(string body) => Api(new Content(body));

    private static ContentApi Api(Content content)
    {
        var options = Options.Create(new ContentDesignerOptions { ApiBaseUrl = "http://gateway" });
        var gateway = new Gateway(content.CreateClient("gateway"), new HttpContextAccessor { HttpContext = new DefaultHttpContext() },
            Substitute.For<ITenantContext>(), new ServiceTokenSource(content, options), options);
        return new ContentApi(gateway);
    }

    [Fact]
    public async Task AWorkingPostHasItsSitePathSlugsAndTranslations()
    {
        var post = await Api("""
            {"id":7,"title":"T","version":3,"publicId":"pub-7","permalink":"/api/content/public/pub-7","schemaId":"post.news","schemaVersion":2,
             "document":{},"urlPrefix":"news","canonicalPath":"/news/live","slugs":{"en":"live","ar":"مباشر"},
             "translations":[{"language":"ar","title":"x"}],"plannedPaths":{"und":"/news/2026/12/02/pub-7"}}
            """).GetPostAsync(7, Ct);

        post.ShouldNotBeNull();
        post.Permalink.ShouldBe("/api/content/public/pub-7");
        post.CanonicalPath.ShouldBe("/news/live");
        post.Slugs.ShouldNotBeNull()["ar"].ShouldBe("مباشر");
        post.Translations.ShouldBe(["ar"]);
        post.PlannedPaths.ShouldNotBeNull()["und"].ShouldBe("/news/2026/12/02/pub-7");
    }

    [Fact]
    public async Task ATranslationsTextsAreReadAndWrittenBack()
    {
        var server = new Content("""
            {"id":7,"title":"T","version":3,"publicId":"pub-7","schemaId":"post.news","schemaVersion":2,"document":{},
             "translations":[{"language":"ar","nodes":{"$root":{"headline":{"value":"عنوان","sourceHash":"h1"}}},"updatedBy":"u"}]}
            """);
        var api = Api(server);

        var overlay = (await api.GetPostAsync(7, Ct))!.Overlays.ShouldHaveSingleItem();
        overlay.Language.ShouldBe("ar");
        overlay.Nodes["$root"]["headline"].Value.GetString().ShouldBe("عنوان");

        await api.SetPostTranslationAsync(7, 3, "ar", overlay.Nodes, Ct);
        server.Calls[^1].ShouldStartWith("PUT /api/content/posts/7/translations/ar ");
        server.Calls[^1].ShouldContain("\"sourceHash\":\"h1\"");

        await api.SetPostTranslationAsync(7, 3, "ar", new Dictionary<string, IReadOnlyDictionary<string, OverlayText>>(), Ct);
        server.Calls[^1].ShouldStartWith("DELETE /api/content/posts/7/translations/ar?version=3");
    }

    [Theory]
    [InlineData(""","canonicalPath":"/news/final-day" """, "/news/final-day")]
    [InlineData("", null)] // published before URL prefixes
    public async Task APublishedPostHasItsSitePathWhenContentGivesOne(string field, string? expected)
    {
        var post = await Api($$"""
            {"id":7,"publicId":"pub-7","permalink":"/api/content/public/pub-7","title":"T","publishedAt":"2026-11-20T09:00:00Z",
             "schemaId":"post.news","schemaVersion":2,"document":{},"servedLanguages":["en"]{{field}}}
            """).GetPublishedAsync("pub-7", null, Ct);

        post.ShouldNotBeNull().CanonicalPath.ShouldBe(expected);
    }

    private const string ContentId = "11111111-1111-1111-1111-111111111111";

    [Theory]
    [InlineData(false, "POST /api/content/contents/11111111-1111-1111-1111-111111111111/lock {\"postId\":7}")]
    [InlineData(true, "POST /api/content/contents/11111111-1111-1111-1111-111111111111/lock/refresh")]
    public async Task ALockIsTakenOrRefreshedThroughContent(bool refresh, string call)
    {
        var content = new Content("""
            {"applies":true,"lock":{"holderId":"u-1","runId":"r-1","since":"2026-11-29T09:00:00Z","expiresAt":"2026-11-29T09:30:00Z",
             "mine":true,"canForce":false}}
            """);

        var answer = await Api(content).LockContentAsync(ContentId, 7, refresh, Ct);

        content.Calls.ShouldHaveSingleItem().ShouldBe(call);
        answer.Applies.ShouldBeTrue();
        answer.Lock.ShouldNotBeNull().Mine.ShouldBeTrue();
        answer.Lock.ExpiresAt.ShouldBe(new DateTimeOffset(2026, 11, 29, 9, 30, 0, TimeSpan.Zero));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.MethodNotAllowed)]
    public async Task AContentWithoutLockRoutesHasNoLocks(HttpStatusCode status) =>
        (await Api(new Content("{}", status)).LockContentAsync(ContentId, 7, false, Ct)).Applies.ShouldBeFalse();

    [Theory]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task ContentsRefusalOfALockIsPassedOn(HttpStatusCode status)
    {
        var refused = await Should.ThrowAsync<UseCases.Ports.ExternalApiException>(
            () => Api(new Content("""{"detail":"locked"}""", status)).LockContentAsync(ContentId, 7, false, Ct));

        refused.Status.ShouldBe((int)status);
    }

    [Fact]
    public async Task APostsContentsCarryTheirLocks()
    {
        var post = await Api("""
            {"id":7,"title":"T","version":3,"publicId":"pub-7","schemaId":"post.news","schemaVersion":2,"document":{},
             "contents":[{"contentId":"11111111-1111-1111-1111-111111111111","order":0,"required":true,"nodeId":"n-1","fieldKey":"block.heading","fieldVersion":1,
               "stage":"in-progress","revision":1,"lock":{"holderId":"u-2","runId":"r-1","since":"2026-11-29T09:00:00Z",
               "expiresAt":"2026-11-29T09:30:00Z","mine":false,"canForce":false}}]}
            """).GetPostAsync(7, Ct);

        var held = post.ShouldNotBeNull().Contents.ShouldHaveSingleItem().Lock.ShouldNotBeNull();
        held.HolderId.ShouldBe("u-2");
        held.Mine.ShouldBeFalse();
    }

    [Fact]
    public async Task APostListIsReadFromContentsPublicListsInTheAskedDisplayAndView()
    {
        var content = new Content("""
            {"language":"ar","display":"card","device":"amp","amp":true,"items":[
              {"publicId":"a","title":"A","summary":"s","path":"/ar/news/a","html":"<div>a</div>"},
              {"publicId":"b","title":"B","path":"/ar/news/b"}]}
            """);
        var api = Api(content);

        var section = await api.ListPublishedAsync(new PostListAsk("ar", "section", "12", "card", "amp", 4, 3), Ct);
        await api.ListPublishedAsync(new PostListAsk("en", "tag", "34", "teaser", null, 6, 2), Ct);
        var one = await api.ListPublishedAsync(new PostListAsk("en", "post", "b", "card", null, 1, 2), Ct);

        content.Calls.ShouldBe([
            "GET /api/content/public/lists/ar/terms/12?pageSize=4&display=card&heading=3&device=amp",
            "GET /api/content/public/lists/en/concepts/34?pageSize=6&display=teaser&heading=2",
            "GET /api/content/public/lists/en?pageSize=1&display=card&heading=2&post=b"
        ]);
        section.ShouldNotBeNull().Amp.ShouldBeTrue();
        section.Items.ShouldBe([new PublicPost("a", "A", "s", "/ar/news/a", "<div>a</div>"), new PublicPost("b", "B", null, "/ar/news/b", null)]);
        one.ShouldNotBeNull().Items.ShouldHaveSingleItem().PublicId.ShouldBe("b");
    }

    [Fact]
    public async Task AListOfNothingAContentKnowsIsNull() =>
        (await Api(new Content("{}", HttpStatusCode.NotFound)).ListPublishedAsync(new PostListAsk("en", "section", "9", "card", null, 5, 2), Ct))
            .ShouldBeNull();
}
