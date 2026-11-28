using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Http;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;

namespace soft.square.net.WebApi.Modules.ContentDesigner.IntegrationTests.Http;

/// <summary>What the module reads of Content's answers to say where a post is public.</summary>
public class ContentApiTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Content(string body) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
    }

    private static ContentApi Api(string body)
    {
        var content = new Content(body);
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
             "translations":[{"language":"ar","title":"x"}]}
            """).GetPostAsync(7, Ct);

        post.ShouldNotBeNull();
        post.Permalink.ShouldBe("/api/content/public/pub-7");
        post.CanonicalPath.ShouldBe("/news/live");
        post.Slugs.ShouldNotBeNull()["ar"].ShouldBe("مباشر");
        post.Translations.ShouldBe(["ar"]);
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
}
