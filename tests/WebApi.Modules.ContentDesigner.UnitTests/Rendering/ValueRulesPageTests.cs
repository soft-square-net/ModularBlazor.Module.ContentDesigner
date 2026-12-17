using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.DynamicFields.Rendering.Logic;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Rendering;

/// <summary>
/// A field's value rules (DynamicFields' docs/field-rules.md) on designed pages. A designed page's body is drawn by this
/// module, not by DynamicFields' displays, so the rules are applied to the post's values first: a value its "show when"
/// rule hides is not on the page, and a calculated value is the computed one, whatever was stored for it. Both the post's
/// own values and a content's.
/// </summary>
public class ValueRulesPageTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string PostScore = "Ahly three, Zamalek two";
    private const string ContentScore = "Salah scored after the break";

    private static JsonElement Stored(bool finished) => JsonDocument.Parse($$"""
    {
      "schemaId": "post.news", "schemaVersion": 2,
      "content": { "headline": "The Cairo derby", "home": 3, "away": 2, "finished": {{(finished ? "true" : "false")}},
                   "score": "{{PostScore}}", "goals": "Typed by hand" },
      "style": {},
      "children": [
        { "nodeId": "n-match", "schemaId": "block.match", "schemaVersion": 1,
          "content": { "home": 1, "away": 0, "finished": {{(finished ? "true" : "false")}}, "score": "{{ContentScore}}", "goals": "Also typed by hand" },
          "style": {}, "children": [] }
      ]
    }
    """).RootElement.Clone();

    /// <summary>A match's values: the score shows once the match has finished, the goals are counted.</summary>
    private static RenderField Field(string key, int version, bool root)
    {
        List<RenderProperty> values =
        [
            new("home", "Home goals", PropertyKind.Integer),
            new("away", "Away goals", PropertyKind.Integer),
            new("finished", "Finished", PropertyKind.Boolean),
            new("score", "Final score", PropertyKind.Text)
            {
                Rules = new ValueRules(VisibleWhen: new ValueCondition([new ValueTest("finished", TestOperator.Is, ["true"])]))
            },
            new("goals", "Goals", PropertyKind.Text)
            {
                Rules = new ValueRules(Formula: root ? "concat(\"Goals in the match: \", home + away)" : "concat(\"Goals so far: \", home + away)")
            }
        ];
        if (root) values.Insert(0, new("headline", "Headline", PropertyKind.Text, SchemaProperty: "headline"));
        return new RenderField(key, version, key, root ? "NewsArticle" : "WebPageElement", values, CanBeRoot: root);
    }

    private static DesignWorkbench Workbench()
    {
        var fields = Bench.Fields();
        fields.GetRenderFieldAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<RenderField?>(call.ArgAt<string>(0) switch
            {
                "post.news" => Field("post.news", 2, root: true),
                "block.match" => Field("block.match", 1, root: false),
                _ => null
            }));
        return Bench.Workbench(fields);
    }

    private static DesignViews Views()
    {
        IReadOnlyList<Region> regions = [new("main", RegionKind.Section)];
        IReadOnlyList<Placement> placements =
            [new("prop:headline", "main", 0), new("prop:score", "main", 1), new("prop:goals", "main", 2), new("content:match", "main", 3)];
        return new DesignViews(new ViewDesign(regions, placements),
            ViewDesign.Inherit(ViewKind.Mobile), ViewDesign.Inherit(ViewKind.Mobile), ViewDesign.Inherit(ViewKind.Mobile));
    }

    private static async Task<string> PublishedAsync(bool finished, bool amp)
    {
        var post = new PublishedPost(7, "pub-7", Samples.Permalink, "The Cairo derby", new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero),
            "post.news", 2, Stored(finished), [], "post.news", "/en/news/the-cairo-derby")
        {
            OriginalLanguage = "en",
            Addresses = [("en", "/en/news/the-cairo-derby")]
        };
        var design = new PublishedDesign(1, Views(), 2, new Dictionary<string, int>(),
            new Dictionary<string, string> { ["match"] = "n-match" }, "editor", DateTimeOffset.UnixEpoch);
        return (await Workbench().RenderPublishedAsync(design, post, amp, "en", Ct, new Dictionary<string, RenderPostList>())).Html;
    }

    private static async Task<string> DraftAsync(bool finished)
    {
        var post = new ContentPost(7, "pub-7", Samples.Permalink, "The Cairo derby", "post.news", 2, 3, Stored(finished),
            [new("match", "n-match", "block.match", 1, 0, false, 1, 1, null, "accepted")], UrlPrefix: "news");
        return (await Workbench().RenderDraftAsync(Views(), post, amp: false, "en", Ct)).Html;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AValueItsShowWhenRuleHidesIsNotOnThePublishedPage(bool amp)
    {
        var html = await PublishedAsync(finished: false, amp);

        html.ShouldContain("The Cairo derby");
        html.ShouldNotContain(PostScore);
        html.ShouldNotContain(ContentScore);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheValueIsOnThePublishedPageWhenItsRuleHolds(bool amp)
    {
        var html = await PublishedAsync(finished: true, amp);

        html.ShouldContain(PostScore);
        html.ShouldContain(ContentScore);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACalculatedValueIsTheComputedOneOnThePublishedPage(bool amp)
    {
        var html = await PublishedAsync(finished: true, amp);

        html.ShouldContain("Goals in the match: 5");
        html.ShouldContain("Goals so far: 1");
        html.ShouldNotContain("Typed by hand");
        html.ShouldNotContain("Also typed by hand");
    }

    [Fact]
    public async Task TheDraftPreviewShowsWhatReadersWillGet()
    {
        var html = await DraftAsync(finished: false);

        html.ShouldContain("The Cairo derby");
        html.ShouldNotContain(PostScore);
        html.ShouldNotContain(ContentScore);
        html.ShouldContain("Goals in the match: 5");
        html.ShouldContain("Goals so far: 1");
        html.ShouldNotContain("Typed by hand");
        html.ShouldNotContain("Also typed by hand");
    }
}
