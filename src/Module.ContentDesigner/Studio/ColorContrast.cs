using System.Globalization;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// The contrast check of a custom color (the server's design check says the same, Core's <c>OverrideTokens</c>):
/// <c>color</c> against the light page, <c>color-dark</c> (or <c>color</c> when there is none) against the dark one,
/// below WCAG AA's 4.5:1 for normal text.
/// </summary>
public static class ColorContrast
{
    public const string LightBackground = "#ffffff";
    public const string DarkBackground = "#121212";
    public const double MinContrast = 4.5;

    /// <summary>The WCAG contrast ratio of two colors (#rgb or #rrggbb): 1 to 21.</summary>
    public static double Ratio(string foreground, string background)
    {
        var (a, b) = (Luminance(foreground), Luminance(background));
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    public static IEnumerable<(string Token, string Color, string Background, double Ratio)> HardToRead(IReadOnlyDictionary<string, string>? tokens)
    {
        if (tokens is null) yield break;
        if (tokens.GetValueOrDefault(Tokens.Color) is { } light && Tokens.IsColor(light) && Ratio(light, LightBackground) is var l && l < MinContrast)
            yield return (Tokens.Color, light, LightBackground, l);
        var dark = tokens.GetValueOrDefault(Tokens.ColorDark) ?? tokens.GetValueOrDefault(Tokens.Color);
        if (dark is not null && Tokens.IsColor(dark) && Ratio(dark, DarkBackground) is var d && d < MinContrast)
            yield return (tokens.ContainsKey(Tokens.ColorDark) ? Tokens.ColorDark : Tokens.Color, dark, DarkBackground, d);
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
