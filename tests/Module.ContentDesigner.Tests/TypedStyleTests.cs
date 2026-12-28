using soft.square.net.ContentDesigner.Rendering;
using soft.square.net.ContentDesigner.Rendering.Amp;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.Share.All;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// DynamicFields v2 typed style in the Studio: the shared token table with the typed tokens, how they are written
/// (data-mb-fg / bg / font-size), the canvas and AMP CSS, and the picker a color or font opens.
/// </summary>
public class TypedStyleTests
{
    /// <summary>The Studio's copy of the table, written out (Core's StyleTokens and DynamicFields hold the same lines).</summary>
    [Fact]
    public void The_studio_offers_the_shared_table() =>
        string.Join("; ", Tokens.Values.OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => $"{v.Key}={string.Join(",", v.Value)}"))
            .ShouldBe("align=start,center,end; aspect=auto,1-1,4-3,3-2,16-9,21-9,3-4,9-16; "
                + "background=primary,secondary,surface,text,muted,accent,inverse,brand-1,brand-2; columns=1,2,3,4,5,6,7,8,9,10,11,12; "
                + "font=body,heading,serif,sans,mono; fontSize=xs,sm,md,lg,xl,2xl,3xl,4xl; "
                + "foreground=primary,secondary,surface,text,muted,accent,inverse,brand-1,brand-2; "
                + "layout=standard,wide,full; level=h1,h2,h3,h4,h5,h6; radius=none,xs,sm,md,lg,xl,2xl,3xl,4xl,full; rows=1,2,3,4,5,6,7,8,9,10,11,12; "
                + "shadow=none,2xs,xs,sm,md,lg,xl,2xl; size=sm,md,lg,xl; spacing=none,sm,md,lg,xl; textShadow=none,2xs,xs,sm,md,lg; "
                + "tone=default,muted,accent,inverse; weight=normal,bold; width=content,wide,full,half,third");

    [Theory]
    [InlineData("foreground", "color")]
    [InlineData("background", "color")]
    [InlineData("font", "font")]
    [InlineData("fontSize", "scale")]
    [InlineData("columns", "count")]
    [InlineData("rows", "count")]
    [InlineData("tone", "token")]
    public void Each_token_has_its_type(string token, string type) => Tokens.TypeOf(token).ShouldBe(type);

    [Fact]
    public void A_theme_color_is_an_override_a_raw_color_never()
    {
        Tokens.IsOverride("foreground", "brand-2").ShouldBeTrue();
        Tokens.IsOverride("foreground", "#ff0000").ShouldBeFalse();
        Tokens.IsOverride("color", "#ff0000").ShouldBeFalse();
        Tokens.IsOverride("color-dark", "#ff0000").ShouldBeFalse();
        Tokens.ForNode.ShouldContain("foreground");
        Tokens.ForRegion.ShouldContain("background");
    }

    /// <summary>The corner and shadow scales are set on a display's parts in the studio, as in DynamicFields' display designer.</summary>
    [Fact]
    public void A_display_part_takes_corners_and_shadows()
    {
        foreach (var token in new[] { "radius", "shadow", "textShadow" })
        {
            Tokens.ForNode.ShouldContain(token);
            Tokens.IsOverride(token, "none", node: true).ShouldBeTrue();
        }
        Tokens.ForNode.ShouldBeSubsetOf(Tokens.Values.Keys);
    }

    [Fact]
    public void Typed_tokens_are_written_as_the_stylesheets_attributes()
    {
        var map = new TokenMap();
        map.SetStyle(System.Text.Json.JsonDocument.Parse("""
            { "foreground": "accent", "background": "surface", "fontSize": { "base": "sm", "lg": "4xl" }, "font": "serif", "rows": "2", "Bad": "x" }
            """).RootElement);

        var attributes = map.Attributes();

        attributes["data-mb-fg"].ShouldBe("accent");
        attributes["data-mb-bg"].ShouldBe("surface");
        attributes["data-mb-font-size"].ShouldBe("sm");
        attributes["data-mb-font-size-lg"].ShouldBe("4xl");
        attributes["data-mb-font"].ShouldBe("serif");
        attributes["data-mb-rows"].ShouldBe("2");
        attributes.Keys.ShouldNotContain("data-mb-foreground");
        attributes.Keys.ShouldNotContain("data-mb-Bad");
    }

    [Fact]
    public void The_canvas_shows_theme_colors_as_palette_variables()
    {
        var view = new DView([new DRegion("body", "Section")],
        [
            new DPlacement("content:x", "body", 0, Tokens: new Dictionary<string, string> { ["foreground"] = "brand-1", ["background"] = "#000" },
                Nodes: [new DNode("caption", new Dictionary<string, string> { ["background"] = "muted" })])
        ]);

        var css = CanvasOverrides.Css(view, showHidden: false);

        css.ShouldContain("color: var(--mb-color-brand-1)");
        css.ShouldContain("[data-df-id=\"caption\"] { background-color: var(--mb-color-muted); }");
        css.ShouldNotContain("#000"); // never a raw value as a theme color
    }

    [Fact]
    public void Amp_pages_style_the_typed_tokens_within_the_limit()
    {
        AmpStyles.Css.ShouldContain("[data-mb-fg=\"accent\"]{color:#2196f3}");
        AmpStyles.Css.ShouldContain("[data-mb-font-size=\"4xl\"]{font-size:2.25rem}");
        AmpStyles.Css.ShouldContain("[data-mb-columns=\"9\"]");
        AmpStyles.Css.ShouldContain("[data-mb-radius=\"lg\"]{border-radius:.5rem}");
        AmpStyles.Css.ShouldContain("[data-mb-shadow=\"none\"]{box-shadow:");
        AmpStyles.Css.ShouldContain("[data-mb-text-shadow=\"sm\"]{text-shadow:");
        AmpStyles.Css.ShouldNotContain("var(");
        System.Text.Encoding.UTF8.GetByteCount(AmpStyles.Css).ShouldBeLessThan(AmpStyles.MaxBytes);
    }

    /// <summary>A catalog: its dialogs, which capability each provides, and what a picker answers.</summary>
    private sealed class Catalog(object? answer, params (string Id, string? Provides)[] dialogs) : IModuleDialogs
    {
        public object? Parameters { get; private set; }

        public Task<DialogResult> ShowAsync(string dialogId, object? parameters = null, DialogOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Parameters = parameters;
            return Task.FromResult(answer is null ? DialogResult.Cancel() : DialogResult.Ok(answer));
        }

        public bool IsAvailable(string dialogId) => dialogs.Any(d => d.Id == dialogId);

        public IReadOnlyList<ModuleDialogInfo> FindProviders(string capability) =>
            [.. dialogs.Where(d => d.Provides == capability).Select(d => new ModuleDialogInfo(d.Id, Provides: [capability]))];
    }

    [Fact]
    public void A_color_or_font_opens_the_first_picker_installed_else_the_select_stays()
    {
        ThemePickers.For(new Catalog(null, ("platform/pick-color", "picker:color"), ("Module.Brand/pick-color", "picker:color")), "foreground")
            .ShouldBe("platform/pick-color");
        ThemePickers.For(new Catalog(null, ("platform/pick-font", null)), "font").ShouldBe("platform/pick-font"); // by id
        ThemePickers.For(new Catalog(null), "background").ShouldBeNull();
        ThemePickers.For(new Catalog(null, ("platform/pick-color", "picker:color")), "fontSize").ShouldBeNull(); // scale: the select
        ThemePickers.For(null, "foreground").ShouldBeNull();
    }

    [Fact]
    public async Task The_picker_gets_the_tokens_offered_and_only_one_of_them_is_taken()
    {
        var catalog = new Catalog(new { ids = new[] { "muted" }, items = new[] { new { id = "muted", text = "Muted" } } });

        (await ThemePickers.PickAsync(catalog, "platform/pick-color", "Text color", ["primary", "muted"], "primary")).ShouldBe("muted");
        var sent = System.Text.Json.JsonSerializer.SerializeToElement(catalog.Parameters);
        sent.GetProperty("values").EnumerateArray().Select(v => v.GetString()).ShouldBe(["primary", "muted"]);
        sent.GetProperty("selected")[0].GetString().ShouldBe("primary");

        (await ThemePickers.PickAsync(new Catalog(new { ids = new[] { "#123456" }, items = Array.Empty<object>() }), "platform/pick-color",
            "Text color", ["primary"], null)).ShouldBeNull();
        (await ThemePickers.PickAsync(new Catalog(null), "platform/pick-color", "Text color", ["primary"], null)).ShouldBeNull();
    }
}
