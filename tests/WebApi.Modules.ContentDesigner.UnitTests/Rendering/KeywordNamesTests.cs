using System.Text.Json.Nodes;
using NSubstitute;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;
using Df = soft.square.net.DynamicFields.Rendering.Model;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Rendering;

/// <summary>
/// Keyword and Term values hold ids: the page shows their names (Keywords' and Taxonomies' lookups), a link each where the
/// site has a page for them, and DynamicFields gets the names for the JSON-LD.
/// </summary>
public class KeywordNamesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The sample kind with keywords (Keywords concepts) and a section (a Taxonomies term).</summary>
    private static readonly FieldVersionInfo Kind = Samples.Kind with
    {
        Values = [.. Samples.Kind.Values, new("keywords", "Keywords", "Keyword", false, true, "keywords"), new("section", "Section", "Term", false, false, "articleSection")]
    };

    private static ContentPost Post()
    {
        var document = JsonNode.Parse(Samples.DocumentJson)!;
        document["content"]!["keywords"] = new JsonArray("5", "12", "99");
        document["content"]!["section"] = "5";
        return Samples.Post() with { Document = JsonDocument.Parse(document.ToJsonString()).RootElement.Clone() };
    }

    private static DesignViews Design()
    {
        var views = Samples.Design();
        return views with
        {
            Mobile = views.Mobile with
            {
                Placements = [.. views.Mobile.AllPlacements, new("prop:keywords", "head", 5), new("prop:section", "head", 6)]
            }
        };
    }

    private static ITermsApi Lookups() => Bench.Terms(
        [new("5", "Gaza", "gaza"), new("12", "Elections", "elections")],
        [new("5", "Sport", "sport", "sections")]);

    private static IFieldsApi Fields()
    {
        var fields = Bench.Fields();
        fields.GetFieldVersionAsync("post.news", Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<FieldVersionInfo?>(Kind));
        return fields;
    }

    private static async Task<string> Canonical(ITermsApi terms, ContentDesignerOptions? options = null, string? culture = null) =>
        (await Bench.Workbench(Fields(), options: options, terms: terms).RenderDraftAsync(Design(), Post(), amp: false, culture, Ct)).Html;

    [Fact]
    public async Task KeywordsAndTermsShowByNameAndAnUnknownIdIsLeftOut()
    {
        var html = await Canonical(Lookups());

        html.ShouldContain(">Gaza, Elections</p>");
        html.ShouldContain(">Sport</p>");
        html.ShouldNotContain("5, 12");
        html.ShouldNotContain("99");
    }

    [Fact]
    public async Task WithAddressSettingsEachNameIsALink()
    {
        var options = new ContentDesignerOptions
        {
            SiteBaseUrl = "https://news.example",
            KeywordUrlTemplate = "/tag/{slug}",
            TermUrlTemplate = "https://{tenant}.news.example/{scheme}/{slug}",
            Studio = new StudioOptions { DefaultCulture = "en" } // the samples are English
        };

        var html = await Canonical(Lookups(), options);

        html.ShouldContain("<a href=\"https://news.example/tag/gaza\" rel=\"tag\">Gaza</a>, <a href=\"https://news.example/tag/elections\" rel=\"tag\">Elections</a>");
        html.ShouldContain("<a href=\"https://acme.news.example/sections/sport\" rel=\"tag\">Sport</a>");
    }

    [Fact]
    public async Task ConceptsAreAskedForInThePagesLanguageAndListedWithAnArabicComma()
    {
        var terms = Bench.Terms([new("5", "غزة", "gaza"), new("12", "انتخابات", "elections")]);

        var html = await Canonical(terms, culture: "ar");

        await terms.Received().ConceptsAsync(Arg.Is<IReadOnlyCollection<string>>(ids => ids.SequenceEqual(new[] { "5", "12", "99" })), "ar", Arg.Any<CancellationToken>());
        System.Net.WebUtility.HtmlDecode(html).ShouldContain(">غزة، انتخابات</p>"); // the page encodes non-ASCII text
    }

    [Fact]
    public async Task WithoutKeywordsOrTaxonomiesNoIdsShow()
    {
        var html = await Canonical(Bench.Terms());

        html.ShouldNotContain("5, 12");
        html.ShouldNotContain("data-mb-part=\"prop:keywords\"");
    }

    [Fact]
    public async Task TheJsonLdGetsTheNamesByIdAConceptBeforeATerm()
    {
        var fields = Fields();
        var workbench = Bench.Workbench(fields, terms: Lookups());

        await workbench.RenderDraftAsync(Design(), Post(), amp: false, null, Ct);

        await fields.Received().BuildJsonLdAsync(Arg.Any<JsonNode>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<IReadOnlyDictionary<string, RenderAsset>?>(),
            Arg.Is<IReadOnlyDictionary<string, string>?>(names => names != null && names.Count == 2 && names["5"] == "Gaza" && names["12"] == "Elections"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task InTheHeadAKeywordAndATermOfTheSameNumberEachKeepTheirOwnName()
    {
        var fields = Fields();
        fields.GetRenderFieldAsync("post.news", Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<Df.RenderField?>(
            new("post.news", 2, "News", "NewsArticle",
            [
                new Df.RenderProperty("keywords", "Keywords", Df.PropertyKind.Keyword, Multiple: true, SchemaProperty: "keywords"),
                new Df.RenderProperty("section", "Section", Df.PropertyKind.Term, SchemaProperty: "articleSection")
            ], CanBeRoot: true)));

        // Keyword 5 is Gaza, term 5 is Sport.
        var html = (await Bench.Workbench(fields, terms: Lookups()).RenderDraftAsync(Design(), Post(), amp: false, "en", Ct)).Html;

        html.ShouldContain("<meta property=\"article:section\" content=\"Sport\">");
        html.ShouldContain("<meta property=\"article:tag\" content=\"Gaza\">");
        html.ShouldContain("\"articleSection\":\"Sport\"");
    }

    [Fact]
    public async Task ThePostsKeywordAndTermIdsAreCollected()
    {
        var postFields = new PostFields(Kind, new Dictionary<string, FieldVersionInfo>());

        DesignWorkbench.ValueIds(Post().Document, postFields, "Keyword").ShouldBe(["5", "12", "99"]);
        DesignWorkbench.ValueIds(Post().Document, postFields, "Term").ShouldBe(["5"]);
        // No keyword or term here; without an author address the byline adds nothing either.
        (await Bench.Workbench(terms: Bench.Terms(), options: new ContentDesignerOptions { AuthorUrlTemplate = "" }).TermsAsync(Samples.Document, postFields, null, Ct)).ShouldBe(PostTerms.Empty);
    }
}
