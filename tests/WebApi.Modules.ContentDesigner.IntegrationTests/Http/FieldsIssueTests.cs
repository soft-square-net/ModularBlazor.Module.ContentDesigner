using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Http;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;

namespace soft.square.net.WebApi.Modules.ContentDesigner.IntegrationTests.Http;

/// <summary>
/// DynamicFields' issues reach the studio in the caller's language: the module asks in it (Accept-Language) and keeps
/// each issue's stable code and arguments.
/// </summary>
public class FieldsIssueTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Fields(string body) : HttpMessageHandler, IHttpClientFactory
    {
        public List<string> Languages { get; } = [];

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Languages.Add(request.Headers.AcceptLanguage.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
        }
    }

    private static FieldsApi Api(Fields fields)
    {
        var options = Options.Create(new ContentDesignerOptions { ApiBaseUrl = "http://gateway" });
        var gateway = new Gateway(fields.CreateClient("gateway"), new HttpContextAccessor { HttpContext = new DefaultHttpContext() },
            Substitute.For<ITenantContext>(), new ServiceTokenSource(fields, options), options);
        return new FieldsApi(gateway, new MemoryCache(new MemoryCacheOptions()), Substitute.For<ITenantContext>());
    }

    [Theory]
    [InlineData("ar", "ar")]
    [InlineData("en-US", "en-US")]
    public async Task TheNodeIsCheckedInTheCallersLanguageAndKeepsTheCodeAndArgs(string culture, string asked)
    {
        var fields = new Fields("""
            {"valid":false,
             "issues":[{"path":"/content/title","message":"x","code":"max-length","args":{"field":"title","max":"80"}}],
             "warnings":[{"path":"/content/alt","message":"y","code":"not-translated","args":{"language":"en"}}]}
            """);
        var (ui, current) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = new CultureInfo(culture);
        IReadOnlyList<UseCases.Ports.ContentIssue>? issues;
        try
        {
            using var empty = JsonDocument.Parse("{}");
            issues = await Api(fields).ValidateNodeAsync("post.news", 1, empty.RootElement, empty.RootElement, Ct);
        }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, current); }

        fields.Languages.ShouldHaveSingleItem().ShouldBe(asked);
        issues.ShouldNotBeNull().Count.ShouldBe(2);
        var error = issues[0];
        (error.Code, error.Warning, error.Args!["max"]).ShouldBe(("max-length", false, "80"));
        var advice = issues[1];
        (advice.Code, advice.Warning, advice.Args!["language"]).ShouldBe(("not-translated", true, "en"));
    }

    [Fact]
    public async Task AnOlderDynamicFieldsWithoutCodesStillWorks()
    {
        using var empty = JsonDocument.Parse("{}");
        var issues = await Api(new Fields("""{"valid":false,"issues":[{"path":"/content/title","message":"Needed."}]}"""))
            .ValidateNodeAsync("post.news", 1, empty.RootElement, empty.RootElement, Ct);

        var issue = issues.ShouldNotBeNull().ShouldHaveSingleItem();
        (issue.Message, issue.Code, issue.Args).ShouldBe(("Needed.", (string?)null, (IReadOnlyDictionary<string, string>?)null));
    }

    [Fact]
    public async Task AReferenceValueKeepsItsRelationWrittenAsANameOrANumber()
    {
        var field = await Api(new Fields("""
            {"field":{"key":"post.news","version":3,"schemaType":"NewsArticle","properties":[
              {"key":"related","kind":"Reference","required":false,"multiple":true,"reference":{"postKinds":["post.news"],"relation":"IsPartOf"}},
              {"key":"sources","kind":14,"required":false,"multiple":true,"reference":{"relation":1}},
              {"key":"seeAlso","kind":"Reference","required":false,"multiple":true},
              {"key":"headline","kind":"Text","required":true,"multiple":false}]}}
            """)).GetFieldVersionAsync("post.news", 3, Ct);

        field.ShouldNotBeNull().Values.Select(v => v.Relation).ShouldBe(["IsPartOf", "Citation", null, null]);
    }

    /// <summary>A field with no styles and an answer that does not say which styles it has are not the same: only the first drops one.</summary>
    [Theory]
    [InlineData(""","style":[{"key":"tone","values":["calm","loud"]}]""", true)]
    [InlineData(""","style":[]""", true)]
    [InlineData(""","style":null""", false)]
    [InlineData("", false)]
    public async Task AFieldVersionSaysWhetherItListsItsStyles(string style, bool lists)
    {
        var field = await Api(new Fields("""{"field":{"key":"block.note","version":2,"schemaType":"WebPageElement","properties":[]STYLE}}""".Replace("STYLE", style)))
            .GetFieldVersionAsync("block.note", 2, Ct);

        field.ShouldNotBeNull().ListsStyles.ShouldBe(lists);
    }
}
