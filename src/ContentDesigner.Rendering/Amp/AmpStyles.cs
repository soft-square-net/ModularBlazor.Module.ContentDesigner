using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.DesignTokens;

namespace soft.square.net.ContentDesigner.Rendering.Amp;

/// <summary>
/// The AMP page's <c>&lt;style amp-custom&gt;</c>: the editorial pack's token rules for the base breakpoint only (the
/// AMP page is one view, with no container queries), plain colours instead of the theme's palette variables (the
/// design tokens' static light palette), no <c>!important</c>. Kept well under AMP's 75 KB limit.
/// The page follows the tenant's brand (<see cref="For"/>): its primary and secondary colors replace the palette's
/// (every color and tone the theme takes from <c>--mud-palette-primary</c> or <c>--mud-palette-secondary</c>, with a
/// readable contrast color), and its font the body's and headings'. AMP has no dark mode, so the light palette stays the
/// rest.
/// </summary>
public static class AmpStyles
{
    public const int MaxBytes = 75_000;

    // The editorial pack's values for a page without its stylesheet: the soft.square.net.DesignTokens package (MudTail's
    // design-tokens.json), its static light palette and font stacks (an AMP page has no dark mode and no theme variables).
    private static IReadOnlyList<string> Spacing => StyleTable.Values["spacing"];
    private static IReadOnlyDictionary<string, string> Space => ThemeScale.Space;
    private static IReadOnlyDictionary<string, string> TextSize => ThemeScale.TextSize;
    private static IReadOnlyDictionary<string, string> Heading => ThemeScale.Heading;
    private static IReadOnlyDictionary<string, string> Aspect => ThemeScale.Aspect;
    private static IReadOnlyList<string> Columns => StyleTable.Counts;
    private static IReadOnlyDictionary<string, (string Color, string Contrast)> ThemeColors => soft.square.net.DesignTokens.ThemeColors.Static;
    private static IReadOnlyDictionary<string, string> Fonts => ThemeFonts.Static;
    private static IReadOnlyDictionary<string, string> FontSize => ThemeScale.FontSize;
    private static IReadOnlyDictionary<string, (string Bg, string Fg)> Tone => ThemeTones.Static;

    /// <summary>The stylesheet with MudTail's default palette and fonts.</summary>
    public static string Css { get; } = Build(null);

    private static readonly ConcurrentDictionary<RenderTheme, string> Branded = new();

    /// <summary>The stylesheet in a tenant's brand; <see cref="Css"/> when the brand sets nothing a stylesheet can take.</summary>
    public static string For(RenderTheme? theme)
    {
        if (theme?.Safe() is not { } brand) return Css;
        if (Branded.Count > 256) Branded.Clear();
        return Branded.GetOrAdd(brand, Build);
    }

    private const string PrimaryVariable = "--mud-palette-primary";
    private const string SecondaryVariable = "--mud-palette-secondary";

    private static string Build(RenderTheme? brand)
    {
        string? BrandColor(string variable) => variable switch
        {
            PrimaryVariable => brand?.Primary,
            SecondaryVariable => brand?.Secondary,
            _ => null
        };
        // Colors and tones the theme takes from a palette variable the brand sets: the brand's, with a readable contrast.
        var colors = ThemeColors.ToDictionary(c => c.Key, c => BrandColor(soft.square.net.DesignTokens.ThemeColors.PaletteVariable[c.Key]) is { } b
            ? (b, ContrastOf(b)) : c.Value, StringComparer.Ordinal);
        var tones = Tone.ToDictionary(t => t.Key, t => ThemeTones.Css.TryGetValue(t.Key, out var css)
            && css.Bg.StartsWith("var(", StringComparison.Ordinal) && BrandColor(css.Bg[4..^1]) is { } b ? (b, ContrastOf(b)) : t.Value,
            StringComparer.Ordinal);
        var fonts = Fonts.ToDictionary(f => f.Key, f => brand?.Font is { } font && f.Key is "body" or "heading" ? font : f.Value, StringComparer.Ordinal);

        var css = new StringBuilder();
        css.Append("body{margin:0;font-family:").Append(fonts["body"]).Append(";line-height:1.6;color:#1f1f24;background:#fff}");
        css.Append("[data-mb-page]{display:block;padding:0 1rem}");
        css.Append("figure{margin:0 0 1rem}img,video{max-width:100%;height:auto}figcaption{font-size:.875rem;color:#5f6368}");
        css.Append("[data-mb-region]{display:block}");
        css.Append($"[data-mb-width=content]{{max-width:{ThemeScale.Measure["content"]};margin-left:auto;margin-right:auto}}");
        css.Append($"[data-mb-width=wide]{{max-width:{ThemeScale.Measure["wide"]};margin-left:auto;margin-right:auto}}");
        css.Append("[data-mb-width=full]{max-width:none}");
        css.Append("[data-mb-width=half],[data-mb-width=third]{max-width:none}");
        css.Append("[data-mb-align=start]{text-align:start}[data-mb-align=center]{text-align:center}[data-mb-align=end]{text-align:end}");
        foreach (var v in Spacing) css.Append($"[data-mb-spacing={v}]{{padding-top:{Space[v]};padding-bottom:{Space[v]}}}");
        foreach (var (v, (bg, fg)) in tones) css.Append($"[data-mb-tone={v}]{{background-color:{bg};color:{fg}}}");
        foreach (var (v, size) in TextSize) css.Append($"[data-mb-size={v}]{{font-size:{size}}}");
        foreach (var (v, size) in Heading) css.Append($"[data-mb-level={v}]{{font-size:{size};line-height:1.25}}");
        foreach (var (v, weight) in ThemeScale.Weight) css.Append($"[data-mb-weight={v}]{{font-weight:{weight}}}");
        css.Append("h1{font-size:2rem;line-height:1.25}");
        css.Append("[data-mb-aspect]{position:relative}[data-mb-aspect=auto]{aspect-ratio:auto}");
        foreach (var (v, ratio) in Aspect) css.Append($"[data-mb-aspect=\"{v}\"]{{aspect-ratio:{ratio};overflow:hidden}}");
        foreach (var n in Columns) css.Append($"[data-mb-columns=\"{n}\"]{{display:grid;grid-template-columns:repeat({n},minmax(0,1fr));gap:1rem}}");
        foreach (var (v, (color, contrast)) in colors)
            css.Append($"[data-mb-fg=\"{v}\"]{{color:{color}}}[data-mb-bg=\"{v}\"]{{background-color:{color}}}[data-mb-bg=\"{v}\"]:not([data-mb-fg]):not([data-mb-tone]){{color:{contrast}}}");
        foreach (var (v, family) in fonts) css.Append($"[data-mb-font={v}]{{font-family:{family}}}");
        foreach (var (v, size) in FontSize) css.Append($"[data-mb-font-size=\"{v}\"]{{font-size:{size}}}");
        foreach (var n in Columns) css.Append($"[data-mb-rows=\"{n}\"]{{display:grid;grid-template-rows:repeat({n},auto);gap:1rem}}");
        // Corners and shadows (Tailwind's scales). Media directly inside a rounded block takes its corners.
        foreach (var (v, radius) in ThemeScale.Radius) css.Append($"[data-mb-radius=\"{v}\"]{{border-radius:{radius}}}");
        css.Append("[data-mb-radius]>amp-img,[data-mb-radius]>amp-video,[data-mb-radius]>amp-iframe{border-radius:inherit;overflow:hidden}");
        foreach (var (v, shadow) in ThemeScale.Shadow) css.Append($"[data-mb-shadow=\"{v}\"]{{box-shadow:{shadow}}}");
        foreach (var (v, shadow) in ThemeScale.TextShadow) css.Append($"[data-mb-text-shadow=\"{v}\"]{{text-shadow:{shadow}}}");
        css.Append($"[data-mb-layout=standard]{{max-width:{ThemeScale.Layout["standard"]};margin-left:auto;margin-right:auto}}");
        css.Append($"[data-mb-layout=wide]{{max-width:{ThemeScale.Layout["wide"]};margin-left:auto;margin-right:auto}}");
        css.Append("[data-mb-layout=full]{max-width:none}");
        for (var n = 1; n <= 12; n++) css.Append($"[data-mb-span=\"{n}\"]{{grid-column:span {n}/span {n}}}");
        css.Append("[data-mb-span=full]{grid-column:1/-1}");
        css.Append("[data-mb-hidden=true]{display:none}");
        // MD3: a withdrawn file's box (an AMP page takes no style attribute).
        css.Append("[data-cd-withdrawn] div{position:absolute;top:0;right:0;bottom:0;left:0;display:flex;align-items:center;justify-content:center;text-align:center;box-sizing:border-box;padding:1rem;background:#e5e7eb;color:#374151}");
        // Post lists (block.posts): no bullets, cards in a grid, and the list displays' own withdrawn box.
        css.Append("[data-cd-posts]{list-style:none;margin:0;padding:0;display:grid;gap:1rem}");
        css.Append("[data-cd-posts=card]{grid-template-columns:repeat(auto-fill,minmax(min(16rem,100%),1fr))}");
        // Embeds (block.embed): the provider's component in a figure; its caption muted.
        css.Append($"[data-df-embed]{{margin:0 0 1rem}}[data-df-embed] figcaption{{margin-top:.5rem;font-size:{TextSize["sm"]}}}");
        css.Append($"[data-df-embed-link]{{color:{colors["primary"].Item1};overflow-wrap:anywhere}}");
        // Proposal #20's boxes (NewsBoxes): the factbox a muted panel (beside the text on a wide screen), its facts a list;
        // a correction note an accent on its starting edge, one colour per kind. Logical properties, so it mirrors in Arabic.
        var muted = tones.TryGetValue("muted", out var m) ? m.Item1 : colors["surface"].Item1;
        css.Append($"[data-df-box=sidebar]{{display:block;box-sizing:border-box;margin:0 0 1rem;padding:{Space["md"]};border:1px solid {colors["muted"].Item1};border-radius:.5rem}}");
        css.Append($"[data-df-box=sidebar]:not([data-mb-tone]):not([data-mb-bg]),[data-df-box=note]:not([data-mb-tone]):not([data-mb-bg]){{background-color:{muted}}}");
        css.Append("@media (min-width:60rem){[data-df-box=sidebar]{float:inline-end;inline-size:min(20rem,40%);margin-inline-start:1.5rem}}");
        css.Append($"[data-df-box=sidebar] h2{{margin:0 0 .5rem;font-family:{fonts["heading"]};font-size:{TextSize["lg"]};line-height:1.3}}");
        css.Append("[data-df-list]{margin:0;padding-inline-start:1.25rem;list-style:disc}[data-df-list] li{margin-top:.25rem;margin-bottom:.25rem}");
        css.Append($"[data-df-source]{{margin:.5rem 0 0;font-size:{TextSize["sm"]};color:{colors["muted"].Item1}}}");
        css.Append($"[data-df-box=note]{{display:block;margin:0 0 1rem;padding:.75rem 1rem;border-inline-start:4px solid {colors["muted"].Item1};border-radius:.5rem}}");
        foreach (var (kind, token) in NewsBoxes.AccentOf) css.Append($"[data-df-note={kind}]{{border-inline-start-color:{colors[token].Item1}}}");
        css.Append($"[data-df-box=note] p{{margin:0}}[data-df-note-head]{{display:flex;flex-wrap:wrap;gap:.25rem .5rem;margin-bottom:.25rem;font-size:{TextSize["sm"]}}}");
        css.Append($"[data-df-note-label]{{font-weight:{ThemeScale.Weight["bold"]}}}[data-df-box=note] time{{color:{colors["muted"].Item1}}}");
        // Post references (ReferenceCard): a card in the theme's colors (an AMP page takes no style attribute).
        css.Append($"[data-df-card]{{display:grid;gap:.5rem;margin:0 0 1rem;padding:{Space["md"]};border:1px solid {colors["muted"].Item1};border-radius:.5rem;background:{colors["surface"].Item1}}}");
        css.Append($"[data-df-card-title]{{margin:0;font-family:{fonts["heading"]};font-weight:{ThemeScale.Weight["bold"]}}}");
        css.Append($"[data-df-card-title] a{{color:{colors["primary"].Item1}}}");
        css.Append($"[data-df-card-summary]{{margin:0;font-size:{TextSize["sm"]}}}");
        css.Append("amp-layout[data-df-withdrawn]>div{position:absolute;top:0;right:0;bottom:0;left:0;display:flex;align-items:center;justify-content:center;text-align:center;box-sizing:border-box;padding:1rem;background:#e5e7eb;color:#374151}");
        return css.ToString();
    }

    /// <summary>The readable text color on a <c>#rrggbb</c> or <c>#rgb</c> background: white, or the palette's text color.</summary>
    public static string ContrastOf(string hex)
    {
        var dark = ThemeColors["text"].Color;
        var background = Luminance(hex);
        // WCAG contrast with white against the one with the dark text color; ties go to white (MudTail's contrast).
        var withWhite = 1.05 / (background + 0.05);
        var withDark = (background + 0.05) / (Luminance(dark) + 0.05);
        return withWhite >= withDark ? "#ffffff" : dark;
    }

    /// <summary>WCAG relative luminance of a <c>#rrggbb</c> or <c>#rgb</c> color.</summary>
    private static double Luminance(string hex)
    {
        var h = hex.TrimStart('#');
        if (h.Length == 3) h = string.Concat(h.Select(c => $"{c}{c}"));
        double Channel(int at)
        {
            var c = int.Parse(h.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(0) + 0.7152 * Channel(2) + 0.0722 * Channel(4);
    }
}
