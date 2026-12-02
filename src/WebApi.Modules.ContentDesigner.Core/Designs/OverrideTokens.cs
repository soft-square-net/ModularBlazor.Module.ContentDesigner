using System.Globalization;
using System.Text.RegularExpressions;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;

/// <summary>
/// The tokens a placement's <b>overrides</b> may set (the canvas toolbar, SEO rollout wave 7a): every
/// <see cref="StyleTokens"/> token, plus the look only a page sets, which the shared vocabulary (DynamicFields'
/// <c>StyleVocabulary</c>, MudTail's <c>_style-tokens.scss</c>) has no value for yet:
/// <list type="bullet">
/// <item><c>weight</c>: <c>normal</c> or <c>bold</c>;</item>
/// <item><c>color</c>: a custom color, <c>#rgb</c> or <c>#rrggbb</c> (the theme colors are <c>tone</c>);</item>
/// <item><c>color-dark</c>: the custom color in dark mode (none: the same color).</item>
/// </list>
/// A node override inside a display (<see cref="NodeOverride"/>) may not set <c>level</c>: the toolbar changes a
/// heading's size and weight, never its level (the outline's SEO).
/// </summary>
public static partial class OverrideTokens
{
    public const string Weight = "weight";
    public const string Color = "color";
    public const string ColorDark = "color-dark";
    public const string Level = "level";

    /// <summary>The override-only tokens with a fixed list of values.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Values { get; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
    {
        [Weight] = ["normal", "bold"]
    };

    /// <summary>The override-only tokens: those a display's tree can't hold (DynamicFields refuses them).</summary>
    public static IReadOnlySet<string> PageOnly { get; } = new HashSet<string>(StringComparer.Ordinal) { Weight, Color, ColorDark };

    [GeneratedRegex("^#(?:[0-9a-f]{3}|[0-9a-f]{6})$")]
    private static partial Regex ColorPattern();

    /// <summary>A custom color: <c>#rgb</c> or <c>#rrggbb</c>, lowercase.</summary>
    public static bool IsColor(string? value) => value is not null && ColorPattern().IsMatch(value);

    public static bool IsColorToken(string token) => token is Color or ColorDark;

    /// <summary>Whether an override may set the token to the value (a node's override never sets <c>level</c>).</summary>
    public static bool IsKnown(string token, string value, bool node = false) =>
        !(node && token == Level)
        && (StyleTokens.IsKnown(token, value)
            || (Values.TryGetValue(token, out var values) && values.Contains(value))
            || (IsColorToken(token) && IsColor(value)));

    /// <summary>Throws when an override's tokens are not ones the canvas can apply.</summary>
    public static IReadOnlyDictionary<string, string> Checked(IReadOnlyDictionary<string, string>? tokens, string where, bool node = false)
    {
        if (tokens is null || tokens.Count == 0) return StyleTokens.Empty;
        if (tokens.Count > StyleTokens.MaxTokens) throw new DomainException($"{where} has more than {StyleTokens.MaxTokens} style tokens.");
        foreach (var (token, value) in tokens)
        {
            if (IsKnown(token, value, node)) continue;
            if (node && token == Level) throw new DomainException($"{where}: an override inside a display can't change a heading's level, only its size and weight.");
            if (IsColorToken(token)) throw new DomainException($"{where}: '{value}' is not a color (#rgb or #rrggbb, lowercase).");
            var values = StyleTokens.Values.GetValueOrDefault(token) ?? Values.GetValueOrDefault(token);
            throw new DomainException(values is not null
                ? $"{where}: '{value}' is not a value of the style token '{token}' ({string.Join(", ", values)})."
                : $"{where}: '{token}' is not a style token ({string.Join(", ", StyleTokens.Values.Keys.Concat(Values.Keys).Append(Color).Append(ColorDark))}).");
        }
        return new Dictionary<string, string>(tokens, StringComparer.Ordinal);
    }

    // ───────────── contrast ─────────────

    /// <summary>The page's background in light mode (MudTail's editorial pack).</summary>
    public const string LightBackground = "#ffffff";

    /// <summary>The page's background in dark mode.</summary>
    public const string DarkBackground = "#121212";

    /// <summary>The least contrast a text color should have against its background (WCAG AA, normal text).</summary>
    public const double MinContrast = 4.5;

    /// <summary>The WCAG contrast ratio of two colors (1 to 21).</summary>
    public static double Contrast(string foreground, string background)
    {
        var (a, b) = (Luminance(foreground), Luminance(background));
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    /// <summary>
    /// The custom colors of a token set that are hard to read: <c>color</c> against the light background,
    /// <c>color-dark</c> (or <c>color</c> when there is none) against the dark one. Each with its ratio.
    /// </summary>
    public static IEnumerable<(string Token, string Color, string Background, double Ratio)> HardToRead(IReadOnlyDictionary<string, string>? tokens)
    {
        if (tokens is null) yield break;
        if (tokens.GetValueOrDefault(Color) is { } light && IsColor(light) && Contrast(light, LightBackground) is var l && l < MinContrast)
            yield return (Color, light, LightBackground, l);
        var dark = tokens.GetValueOrDefault(ColorDark) ?? tokens.GetValueOrDefault(Color);
        if (dark is not null && IsColor(dark) && Contrast(dark, DarkBackground) is var d && d < MinContrast)
            yield return (tokens.ContainsKey(ColorDark) ? ColorDark : Color, dark, DarkBackground, d);
    }

    private static double Luminance(string color)
    {
        var hex = color.TrimStart('#');
        if (hex.Length == 3) hex = string.Concat(hex.Select(c => new string(c, 2)));
        double Channel(int at)
        {
            var c = int.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(0) + 0.7152 * Channel(2) + 0.0722 * Channel(4);
    }
}
