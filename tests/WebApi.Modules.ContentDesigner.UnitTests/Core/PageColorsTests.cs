namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Core;

/// <summary>
/// Raw page colors to theme tokens (2026-12-08, Q4 (a)): every stored <c>color</c> becomes the nearest theme
/// <c>foreground</c>, every <c>color-dark</c> is dropped, and what moved is reported.
/// </summary>
public class PageColorsTests
{
    private static Dictionary<string, string> T(params (string Token, string Value)[] tokens) => tokens.ToDictionary(t => t.Token, t => t.Value);

    private static DesignViews Views(Placement placement) =>
        new(new ViewDesign([new("a", RegionKind.Section)], [placement]), ViewDesign.Inherit(ViewKind.Mobile),
            ViewDesign.Inherit(ViewKind.Mobile), ViewDesign.Inherit(ViewKind.Mobile));

    [Theory]
    [InlineData("#594ae2", "primary")] // exact: the role wins over its brand alias
    [InlineData("#1e293b", "text")]
    [InlineData("#000", "text")]
    [InlineData("#ffffff", "surface")]
    [InlineData("#1a73e8", "accent")] // the toolbar's old default custom color
    [InlineData("#e91e63", "secondary")]
    [InlineData("#808080", "muted")]
    [InlineData("#6a5acd", "primary")]
    [InlineData("#f5f5f5", "surface")] // near-white: white text on a dark tone
    [InlineData("#ffeb3b", "muted")] // a light color far from white never becomes the page's background color
    [InlineData("#4caf50", "muted")]
    public void A_raw_color_goes_to_the_nearest_theme_color(string hex, string token) =>
        PageColors.Nearest(hex)!.Value.Token.ShouldBe(token);

    [Fact]
    public void An_exact_palette_color_is_at_distance_zero_and_a_non_color_has_none()
    {
        PageColors.Nearest("#ff4081")!.Value.Distance.ShouldBe(0, 0.001);
        PageColors.Nearest("red").ShouldBeNull();
        PageColors.Nearest(null).ShouldBeNull();
    }

    [Fact]
    public void Migrate_maps_color_to_foreground_drops_the_dark_one_and_reports_both()
    {
        var views = Views(new("content:x", "a", Tokens: T(("tone", "muted"), ("color", "#1a73e8"), ("color-dark", "#8ab4f8")),
            Nodes: [new NodeOverride("caption", T(("color", "#202020")))]));

        var (migrated, moves) = PageColors.Migrate(views);

        var placement = migrated.Mobile.AllPlacements.Single();
        placement.Tokens.ShouldBe(T(("tone", "muted"), ("foreground", "accent")), ignoreOrder: true);
        placement.NodeOf("caption")!.Tokens.ShouldBe(T(("foreground", "text")));
        moves.Count.ShouldBe(3);
        moves.ShouldContain(m => m.Token == "color" && m.Node == null && m.Outcome == PageColors.Mapped && m.To == "accent" && m.Hex == "#1a73e8");
        moves.ShouldContain(m => m.Token == "color-dark" && m.Outcome == PageColors.Dropped && m.To == null);
        moves.ShouldContain(m => m.Node == "caption" && m.To == "text");
        Should.NotThrow(() => migrated.Checked());
        PageColors.Holds(migrated).ShouldBeFalse();
    }

    [Fact]
    public void An_existing_foreground_is_kept_and_a_dark_color_alone_leaves_no_tokens()
    {
        var (migrated, moves) = PageColors.Migrate(Views(new("content:x", "a", Tokens: T(("foreground", "primary"), ("color", "#000000")),
            Nodes: [new NodeOverride("caption", T(("color-dark", "#ffffff")))])));

        migrated.Mobile.AllPlacements.Single().Tokens.ShouldBe(T(("foreground", "primary")));
        migrated.Mobile.AllPlacements.Single().NodeOf("caption")!.Tokens.ShouldBeNull();
        moves.Select(m => m.Outcome).ShouldBe([PageColors.Kept, PageColors.Dropped]);
    }

    [Fact]
    public void Views_without_raw_colors_come_back_as_they_were()
    {
        var views = Views(new("content:x", "a", Tokens: T(("tone", "muted"))));
        var (migrated, moves) = PageColors.Migrate(views);
        migrated.ShouldBeSameAs(views);
        moves.ShouldBeEmpty();
    }

    [Fact]
    public void Upgrade_maps_one_token_set()
    {
        PageColors.Upgrade(T(("color", "#594ae2"), ("color-dark", "#000"), ("size", "lg"))).ShouldBe(T(("foreground", "primary"), ("size", "lg")), ignoreOrder: true);
        PageColors.Upgrade(null).ShouldBeNull();
    }
}
