using System.Text;
using soft.square.net.DesignTokens;

namespace soft.square.net.ContentDesigner.Rendering.Amp;

/// <summary>
/// The AMP page's <c>&lt;style amp-custom&gt;</c>: the editorial pack's token rules for the base breakpoint only (the
/// AMP page is one view, with no container queries), plain colours instead of the theme's palette variables (the
/// design tokens' static light palette), no <c>!important</c>. Kept well under AMP's 75 KB limit.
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

    public static string Css { get; } = Build();

    private static string Build()
    {
        var css = new StringBuilder();
        css.Append("body{margin:0;font-family:system-ui,-apple-system,'Segoe UI',Roboto,'Noto Sans Arabic',sans-serif;line-height:1.6;color:#1f1f24;background:#fff}");
        css.Append("[data-mb-page]{display:block;padding:0 1rem}");
        css.Append("figure{margin:0 0 1rem}img,video{max-width:100%;height:auto}figcaption{font-size:.875rem;color:#5f6368}");
        css.Append("[data-mb-region]{display:block}");
        css.Append($"[data-mb-width=content]{{max-width:{ThemeScale.Measure["content"]};margin-left:auto;margin-right:auto}}");
        css.Append($"[data-mb-width=wide]{{max-width:{ThemeScale.Measure["wide"]};margin-left:auto;margin-right:auto}}");
        css.Append("[data-mb-width=full]{max-width:none}");
        css.Append("[data-mb-width=half],[data-mb-width=third]{max-width:none}");
        css.Append("[data-mb-align=start]{text-align:start}[data-mb-align=center]{text-align:center}[data-mb-align=end]{text-align:end}");
        foreach (var v in Spacing) css.Append($"[data-mb-spacing={v}]{{padding-top:{Space[v]};padding-bottom:{Space[v]}}}");
        foreach (var (v, (bg, fg)) in Tone) css.Append($"[data-mb-tone={v}]{{background-color:{bg};color:{fg}}}");
        foreach (var (v, size) in TextSize) css.Append($"[data-mb-size={v}]{{font-size:{size}}}");
        foreach (var (v, size) in Heading) css.Append($"[data-mb-level={v}]{{font-size:{size};line-height:1.25}}");
        css.Append("h1{font-size:2rem;line-height:1.25}");
        css.Append("[data-mb-aspect]{position:relative}[data-mb-aspect=auto]{aspect-ratio:auto}");
        foreach (var (v, ratio) in Aspect) css.Append($"[data-mb-aspect=\"{v}\"]{{aspect-ratio:{ratio};overflow:hidden}}");
        foreach (var n in Columns) css.Append($"[data-mb-columns=\"{n}\"]{{display:grid;grid-template-columns:repeat({n},minmax(0,1fr));gap:1rem}}");
        foreach (var (v, (color, contrast)) in ThemeColors)
            css.Append($"[data-mb-fg=\"{v}\"]{{color:{color}}}[data-mb-bg=\"{v}\"]{{background-color:{color}}}[data-mb-bg=\"{v}\"]:not([data-mb-fg]):not([data-mb-tone]){{color:{contrast}}}");
        foreach (var (v, family) in Fonts) css.Append($"[data-mb-font={v}]{{font-family:{family}}}");
        foreach (var (v, size) in FontSize) css.Append($"[data-mb-font-size=\"{v}\"]{{font-size:{size}}}");
        foreach (var n in Columns) css.Append($"[data-mb-rows=\"{n}\"]{{display:grid;grid-template-rows:repeat({n},auto);gap:1rem}}");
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
        css.Append("amp-layout[data-df-withdrawn]>div{position:absolute;top:0;right:0;bottom:0;left:0;display:flex;align-items:center;justify-content:center;text-align:center;box-sizing:border-box;padding:1rem;background:#e5e7eb;color:#374151}");
        return css.ToString();
    }
}
