using System.Text.Json.Nodes;
using NSubstitute;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;
using Df = soft.square.net.DynamicFields.Rendering.Model;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Rendering;

/// <summary>A byline written as text links to its author's page, in the body and in the head's JSON-LD.</summary>
public class BylineLinkTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly FieldVersionInfo Kind = Samples.Kind with
    {
        Values = [.. Samples.Kind.Values.Where(v => v.Key != "byline"), new("byline", "Byline", "Text", false, false, "author")]
    };

    private static ContentPost Post()
    {
        var document = JsonNode.Parse(Samples.DocumentJson)!;
        document["content"]!["byline"] = "Wafaa Karim";
        return Samples.Post() with { Document = JsonDocument.Parse(document.ToJsonString()).RootElement.Clone() };
    }

    private static DesignViews Design()
    {
        var views = Samples.Design();
        return views with { Mobile = views.Mobile with { Placements = [.. views.Mobile.AllPlacements, new("prop:byline", "head", 5)] } };
    }

    private static async Task<string> Canonical(ContentDesignerOptions? options)
    {
        var fields = Bench.Fields();
        fields.GetFieldVersionAsync("post.news", Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<FieldVersionInfo?>(Kind));
        fields.GetRenderFieldAsync("post.news", Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<Df.RenderField?>(
            new("post.news", 2, "News", "NewsArticle",
                [new Df.RenderProperty("byline", "Byline", Df.PropertyKind.Text, SchemaProperty: "author")], CanBeRoot: true)));
        return (await Bench.Workbench(fields, options: options).RenderDraftAsync(Design(), Post(), amp: false, "en", Ct)).Html;
    }

    [Fact]
    public async Task WithAnAuthorAddressTheBylineAndTheJsonLdLinkToTheAuthorsPage()
    {
        var html = await Canonical(new ContentDesignerOptions
        {
            SiteBaseUrl = "https://news.example" // the Site's author page is the default
        });

        html.ShouldContain("<a href=\"https://news.example/en/authors/wafaa-karim\" rel=\"author\">Wafaa Karim</a>");
        html.ShouldContain("\"url\":\"https://news.example/en/authors/wafaa-karim\"");
    }

    [Theory]
    [InlineData("https://news.example", "")]
    [InlineData("", "/{language}/authors/{slug}")]
    public async Task WithAnEmptySettingOrNoSiteTheBylineIsText(string site, string template)
    {
        var html = await Canonical(new ContentDesignerOptions { SiteBaseUrl = site, AuthorUrlTemplate = template });

        html.ShouldContain(">Wafaa Karim</p>");
        html.ShouldNotContain("rel=\"author\"");
    }

    [Fact]
    public void ANameBecomesTheSameSlugContentUses()
    {
        DesignWorkbench.AuthorSlug("وفاء  كريم.").ShouldBe("وفاء-كريم");
        DesignWorkbench.AuthorSlug(" -- ").ShouldBe("");
    }
}
