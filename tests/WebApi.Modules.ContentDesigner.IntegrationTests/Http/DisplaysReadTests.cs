using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Http;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.IntegrationTests.Http;

/// <summary>
/// DynamicFields' published displays over HTTP: a page asks for them and takes what it gets (<c>ResolveAsync</c>), a
/// publication must know whether it was answered (<c>ReadAsync</c>).
/// </summary>
public class DisplaysReadTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DisplayRef Wide = new("block.image", 1, "wide");
    private static readonly DisplayRef Default = new("block.image", 1, "default");

    private sealed class Answering(HttpStatusCode status, string body) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
    }

    private static DisplaysApi Api(HttpStatusCode status, string body = "{}")
    {
        var http = new Answering(status, body);
        var options = Options.Create(new ContentDesignerOptions { ApiBaseUrl = "http://gateway" });
        return new DisplaysApi(new Gateway(http.CreateClient("gateway"), new HttpContextAccessor { HttpContext = new DefaultHttpContext() },
            Substitute.For<ITenantContext>(), new ServiceTokenSource(http, options), options));
    }

    [Fact]
    public async Task An_answer_holds_the_display_or_none()
    {
        var found = await Api(HttpStatusCode.OK, """
            [ { "field": "block.image", "version": 1, "display": "wide", "fieldFound": true,
                "displays": [ { "key": "wide", "revision": 3, "trees": { "default": { "kind": "stack", "id": "root" } } } ] },
              { "field": "block.image", "version": 1, "display": "default", "fieldFound": true, "displays": [] } ]
            """).ReadAsync([Wide, Default], Ct);

        found[Wide].ShouldNotBeNull().Revision.ShouldBe(3);
        found[Default].ShouldBeNull();
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task A_failure_or_a_refusal_is_told_to_a_publication_but_not_to_a_page(HttpStatusCode status)
    {
        (await Should.ThrowAsync<ExternalApiException>(() => Api(status).ReadAsync([Wide], Ct))).Status.ShouldBe((int)status);
        (await Api(status).ResolveAsync([Wide], Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Without_DynamicFields_there_are_no_displays() =>
        (await Api(HttpStatusCode.NotFound).ReadAsync([Wide], Ct)).ShouldBeEmpty();
}
