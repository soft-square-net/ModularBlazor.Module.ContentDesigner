using System.Text.Json;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Core;

/// <summary>
/// SEO rollout wave 7a in the design model: a placement's overrides (the canvas toolbar), per view: its tokens may set the
/// page-only weight (colors are theme tokens only), and its nodes override single nodes of the content's display.
/// </summary>
public class OverridesModelTests
{
    private static ViewDesign View(Placement placement) => new([new("a", RegionKind.Section)], [placement]);

    private static Dictionary<string, string> T(params (string Token, string Value)[] tokens) => tokens.ToDictionary(t => t.Token, t => t.Value);

    [Fact]
    public void A_placement_takes_weight_beside_the_shared_tokens_and_no_raw_color()
    {
        var view = View(new("content:x", "a", Tokens: T(("tone", "muted"), ("weight", "bold"), ("foreground", "primary")))).Checked("v");

        view.AllPlacements.Single().Tokens!.Count.ShouldBe(3);
        Should.Throw<DomainException>(() => View(new("content:x", "a", Tokens: T(("weight", "heavy")))).Checked("v")).Message.ShouldContain("weight");
        Should.Throw<DomainException>(() => View(new("content:x", "a", Tokens: T(("color", "#1a73e8")))).Checked("v")).Message.ShouldContain("theme tokens only");
        Should.Throw<DomainException>(() => View(new("content:x", "a", Nodes: [new NodeOverride("caption", T(("color-dark", "#8ab4f8")))])).Checked("v"))
            .Message.ShouldContain("theme tokens only");
        Should.Throw<DomainException>(() => View(new("content:x", "a", Tokens: T(("typeface", "serif")))).Checked("v")).Message.ShouldContain("not a style token");
    }

    [Fact]
    public void A_placement_takes_the_typed_tokens_with_theme_values_only()
    {
        var view = View(new("content:x", "a", Tokens: T(("foreground", "brand-1"), ("background", "surface"), ("font", "serif"),
            ("fontSize", "4xl"), ("rows", "12"), ("columns", "9")))).Checked("v");

        view.AllPlacements.Single().Tokens!.Count.ShouldBe(6);
        // Theme colors only: never a raw color.
        Should.Throw<DomainException>(() => View(new("content:x", "a", Tokens: T(("foreground", "#1a73e8")))).Checked("v")).Message.ShouldContain("foreground");
        Should.Throw<DomainException>(() => View(new("content:x", "a", Tokens: T(("font", "comic-sans")))).Checked("v"));
        Should.Throw<DomainException>(() => View(new("content:x", "a", Tokens: T(("fontSize", "5xl")))).Checked("v"));
    }

    [Fact]
    public void A_content_overrides_nodes_of_its_display_by_id()
    {
        var view = View(new("content:x", "a", Nodes:
        [
            new NodeOverride("caption", T(("tone", "muted"), ("weight", "bold"))),
            new NodeOverride("credit", Hidden: true),
            new NodeOverride("empty") // changes nothing: dropped
        ])).Checked("v");

        var nodes = view.AllPlacements.Single().AllNodes;
        nodes.Select(n => n.Node).ShouldBe(["caption", "credit"]);
        nodes[1].Hidden.ShouldBeTrue();
        view.AllPlacements.Single().NodeOf("caption")!.Tokens!["weight"].ShouldBe("bold");
    }

    [Fact]
    public void A_node_override_never_changes_a_heading_s_level()
    {
        Should.Throw<DomainException>(() => View(new("content:x", "a", Nodes: [new NodeOverride("title", T(("level", "h3")))])).Checked("v"))
            .Message.ShouldContain("level");
        Should.NotThrow(() => View(new("content:x", "a", Nodes: [new NodeOverride("title", T(("size", "xl"), ("weight", "bold")))])).Checked("v"));
        Should.NotThrow(() => View(new("content:x", "a", Tokens: T(("level", "h3")))).Checked("v")); // the block's own level stays
    }

    [Fact]
    public void Only_a_content_has_nodes_and_each_node_once_with_an_id()
    {
        Should.Throw<DomainException>(() => View(new("prop:headline", "a", Nodes: [new NodeOverride("n", Hidden: true)])).Checked("v"));
        Should.Throw<DomainException>(() => View(new("content:x", "a", Nodes: [new NodeOverride("n", Hidden: true), new NodeOverride("n", Hidden: true)])).Checked("v"))
            .Message.ShouldContain("twice");
        Should.Throw<DomainException>(() => View(new("content:x", "a", Nodes: [new NodeOverride("a b", Hidden: true)])).Checked("v"));
        Should.Throw<DomainException>(() => View(new("content:x", "a", Nodes: [new NodeOverride("", Hidden: true)])).Checked("v"));
        Should.Throw<DomainException>(() => View(new("content:x", "a",
            Nodes: [.. Enumerable.Range(0, Placement.MaxNodes + 1).Select(i => new NodeOverride($"n{i}", Hidden: true))])).Checked("v"));
    }

    [Fact]
    public void Node_overrides_survive_JSON_and_designs_without_them_read_as_before()
    {
        var json = JsonSerializer.Serialize(View(new("content:x", "a", Nodes: [new NodeOverride("caption", T(("tone", "accent")), true)])), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        json.ShouldContain("\"nodes\":[{\"node\":\"caption\"");

        var back = JsonSerializer.Deserialize<ViewDesign>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.Checked("v");
        back.AllPlacements.Single().NodeOf("caption").ShouldBe(back.AllPlacements.Single().AllNodes.Single());
        JsonSerializer.Deserialize<ViewDesign>("""{"regions":[{"id":"a","kind":"Section"}],"placements":[{"part":"content:x","regionId":"a"}]}""",
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AllPlacements.Single().AllNodes.ShouldBeEmpty();
    }
}

/// <summary>The design checks and a placement's overrides.</summary>
public class OverrideRulesTests
{
    private static DesignContext Context()
    {
        var post = Samples.Post(2);
        return new DesignContext("post.news", 2,
            [.. Samples.Kind.Values.Select(v => new KindValue(v.Key, v.Required, v.SchemaProperty))],
            PostDocuments.Contents(post),
            post.Contents.Select(c => Samples.Block(c.FieldKey)).DistinctBy(f => f.Key)
                .ToDictionary(f => f.Key, f => (IReadOnlyDictionary<string, IReadOnlyList<string>>)f.Styles.ToDictionary(s => s.Key, s => s.Values)),
            new Dictionary<int, BlockTemplateRef>(), _ => new RendererSupport(true, true));
    }

    private static IReadOnlyList<DesignProblem> CheckWith(Func<Placement, Placement> change)
    {
        var views = Samples.Design();
        var mobile = views.Mobile with { Placements = [.. views.Mobile.AllPlacements.Select(p => p.Part == "content:" + Samples.Image ? change(p) : p)] };
        return DesignRules.Check((views with { Mobile = mobile, Desktop = ViewDesign.Inherit(ViewKind.Mobile) }).Checked(), 2, Context());
    }

    [Fact]
    public void Weight_is_not_checked_against_the_field_s_styles()
    {
        var problems = CheckWith(p => p with { Tokens = new Dictionary<string, string> { ["weight"] = "bold" } });

        problems.ShouldNotContain(p => p.Code == DesignRules.Codes.Token);
        problems.HasErrors().ShouldBeFalse();
    }
}
