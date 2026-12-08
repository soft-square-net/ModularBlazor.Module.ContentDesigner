using System.Globalization;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;

/// <summary>One raw color a design held, and what became of it (<see cref="PageColors.Migrate"/>).</summary>
/// <param name="View">The view it was in.</param>
/// <param name="Part">The placement's part.</param>
/// <param name="Node">The node of the display, or null for the placement as a whole.</param>
/// <param name="Token">The old token: <c>color</c> or <c>color-dark</c>.</param>
/// <param name="Hex">The raw color it held.</param>
/// <param name="Outcome"><c>foreground</c> (now <see cref="To"/>), <c>kept</c> (the target already had a foreground, so
/// the raw color was dropped), or <c>dropped</c> (a dark-mode color: the theme's dark palette gives dark mode now).</param>
/// <param name="To">The theme color it became (or the one already there).</param>
/// <param name="Distance">How far the raw color is from <see cref="To"/>'s palette color (CIE76 ΔE; under 10 is close,
/// over 25 a clearly different color), or null.</param>
public sealed record ColorMove(ViewKind View, string Part, string? Node, string Token, string Hex, string Outcome, string? To, double? Distance);

/// <summary>
/// The raw page colors a design may no longer hold (2026-12-08, Q4 (a): colors are theme tokens only). Pages used to set
/// <c>color</c> and <c>color-dark</c> (<c>#rgb</c> / <c>#rrggbb</c>) on a placement or a node; now they set the theme's
/// <c>foreground</c> (and <c>background</c>). <see cref="Migrate"/> maps every stored raw color to the nearest theme
/// color of the light palette (<see cref="Palette"/>) and says what moved; the dark-mode color is dropped, since a theme
/// token follows the dark theme by itself.
/// </summary>
public static class PageColors
{
    /// <summary>The old raw-color tokens.</summary>
    public const string LegacyColor = "color";
    public const string LegacyColorDark = "color-dark";
    public const string Foreground = "foreground";

    public const string Mapped = "foreground";
    public const string Kept = "kept";
    public const string Dropped = "dropped";

    /// <summary>
    /// The theme colors and their light palette value (MudTail's light palette, as the AMP page writes it), in the order a
    /// tie goes: the named roles before the brand aliases that share their value.
    /// </summary>
    public static IReadOnlyList<(string Token, string Hex)> Palette { get; } =
    [
        ("text", "#1e293b"),
        ("primary", "#594ae2"),
        ("secondary", "#ff4081"),
        ("accent", "#2196f3"),
        ("muted", "#64748b"),
        ("surface", "#ffffff"),
        ("inverse", "#1e293b"),
        ("brand-1", "#594ae2"),
        ("brand-2", "#ff4081")
    ];

    private const string Surface = "surface";

    /// <summary>The distance under which a raw color counts as white (CIE76 ΔE).</summary>
    public const double NearWhite = 10;

    /// <summary>The distance over which a mapped color is clearly another color: the report asks to check it by eye.</summary>
    public const double Far = 25;

    public static bool IsLegacy(string token) => token is LegacyColor or LegacyColorDark;

    /// <summary>Whether any view still holds a raw color.</summary>
    public static bool Holds(DesignViews views) =>
        ViewKinds.All.Any(v => views[v].AllPlacements.Any(p => HasLegacy(p.Tokens) || p.AllNodes.Any(n => HasLegacy(n.Tokens))));

    /// <summary>
    /// The nearest theme color to a raw one (<c>#rgb</c> or <c>#rrggbb</c>), with its distance; null when not a color.
    /// <c>surface</c> (the page's background) is a candidate only for a near-white color.
    /// </summary>
    public static (string Token, double Distance)? Nearest(string? hex)
    {
        if (ToLab(hex) is not { } lab) return null;
        (string Token, double Distance)? best = null;
        foreach (var (token, value) in Palette)
        {
            var d = Distance(lab, ToLab(value)!.Value);
            // A text color: the page's own background color only for a raw color that is near-white (white text on a
            // dark tone), never for a light color far from it (yellow, light green), which would turn invisible.
            if (token == Surface && d >= NearWhite) continue;
            if (best is null || d < best.Value.Distance - 1e-9) best = (token, d);
        }
        return best;
    }

    /// <summary>The views without raw colors, and what moved. Views with none come back as they were.</summary>
    public static (DesignViews Views, IReadOnlyList<ColorMove> Moves) Migrate(DesignViews views)
    {
        var moves = new List<ColorMove>();
        var result = views;
        foreach (var view in ViewKinds.All)
        {
            var design = views[view];
            if (!design.AllPlacements.Any(p => HasLegacy(p.Tokens) || p.AllNodes.Any(n => HasLegacy(n.Tokens)))) continue;
            var placements = design.AllPlacements.Select(p => p with
            {
                Tokens = Map(p.Tokens, view, p.Part, null, moves),
                Nodes = p.Nodes is null ? null : [.. p.Nodes.Select(n => n with { Tokens = Map(n.Tokens, view, p.Part, n.Node, moves) })]
            }).ToList();
            result = result.With(view, design with { Placements = placements });
        }
        return (result, moves);
    }

    /// <summary>One token set without raw colors (an imported file's): <c>color</c> becomes the nearest <c>foreground</c>.</summary>
    public static IReadOnlyDictionary<string, string>? Upgrade(IReadOnlyDictionary<string, string>? tokens) =>
        Map(tokens, ViewKind.Mobile, "", null, []);

    private static bool HasLegacy(IReadOnlyDictionary<string, string>? tokens) => tokens is not null && tokens.Keys.Any(IsLegacy);

    private static IReadOnlyDictionary<string, string>? Map(IReadOnlyDictionary<string, string>? tokens, ViewKind view, string part, string? node, List<ColorMove> moves)
    {
        if (!HasLegacy(tokens)) return tokens;
        var map = new Dictionary<string, string>(tokens!.Where(t => !IsLegacy(t.Key)), StringComparer.Ordinal);
        if (tokens!.GetValueOrDefault(LegacyColor) is { } light)
        {
            if (map.GetValueOrDefault(Foreground) is { } existing)
                moves.Add(new(view, part, node, LegacyColor, light, Kept, existing, null));
            else if (Nearest(light) is { } n2)
            {
                map[Foreground] = n2.Token;
                moves.Add(new(view, part, node, LegacyColor, light, Mapped, n2.Token, Math.Round(n2.Distance, 1)));
            }
            else moves.Add(new(view, part, node, LegacyColor, light, Dropped, null, null));
        }
        if (tokens.GetValueOrDefault(LegacyColorDark) is { } dark)
            moves.Add(new(view, part, node, LegacyColorDark, dark, Dropped, null, null));
        return map.Count == 0 ? null : map;
    }

    // ───────────── CIE L*a*b* (D65) ─────────────

    private static (double L, double A, double B)? ToLab(string? color)
    {
        if (color is null || color.Length is not (4 or 7) || color[0] != '#') return null;
        var hex = color[1..];
        if (hex.Length == 3) hex = string.Concat(hex.Select(c => new string(c, 2)));
        if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)) return null;
        static double Linear(int c)
        {
            var v = c / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        var (r, g, b) = (Linear((rgb >> 16) & 0xff), Linear((rgb >> 8) & 0xff), Linear(rgb & 0xff));
        var x = (0.4124 * r + 0.3576 * g + 0.1805 * b) / 0.95047;
        var y = 0.2126 * r + 0.7152 * g + 0.0722 * b;
        var z = (0.0193 * r + 0.1192 * g + 0.9505 * b) / 1.08883;
        static double F(double t) => t > 216.0 / 24389 ? Math.Cbrt(t) : (24389.0 / 27 * t + 16) / 116;
        var (fx, fy, fz) = (F(x), F(y), F(z));
        return (116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz));
    }

    private static double Distance((double L, double A, double B) a, (double L, double A, double B) b) =>
        Math.Sqrt(Math.Pow(a.L - b.L, 2) + Math.Pow(a.A - b.A, 2) + Math.Pow(a.B - b.B, 2));
}
