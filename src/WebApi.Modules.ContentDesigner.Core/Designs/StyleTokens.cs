using soft.square.net.WebApi.Modules.ContentDesigner.Core;
using soft.square.net.DesignTokens;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;

/// <summary>
/// The style tokens a design may set: the platform's style vocabulary, the <c>soft.square.net.DesignTokens</c> package's
/// table (generated from UI.MudTail's <c>design-tokens.json</c>, the one source DynamicFields' style presets and MudTail's
/// <c>_style-tokens.scss</c> use too). A renderer writes each as a <c>data-mb-{token}[-md|-lg]</c> attribute; there are no
/// free classes and no free CSS. Order, span and hidden are placement fields, not tokens.
/// </summary>
public static class StyleTokens
{
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Values => StyleTable.Values;

    /// <summary>The theme colors a <c>foreground</c> or <c>background</c> takes: tokens, never a raw color.</summary>
    public static IReadOnlyList<string> Colors => StyleTable.Colors;

    /// <summary>
    /// The stylesheet attribute of a token, after <c>data-mb-</c>: <c>fg</c> and <c>bg</c> for the colors, the kebab case of
    /// the rest (<c>fontSize</c> → <c>font-size</c>), as DynamicFields' renderer writes them.
    /// </summary>
    public static string AttributeOf(string token) => StyleTable.AttributeOf(token);

    public const int MaxSpan = 12;
    public const int MaxOrder = 24;
    public const int MaxTokens = 20;

    public static bool IsKnown(string token, string value) =>
        Values.TryGetValue(token, out var values) && values.Contains(value);

    /// <summary>A span: 1 to 12 columns, or <c>full</c>.</summary>
    public static bool IsSpan(string? span) =>
        span is null || span == "full" || (int.TryParse(span, out var n) && n is >= 1 and <= MaxSpan && n.ToString() == span);

    /// <summary>Throws when a token set is not one the editorial pack styles.</summary>
    public static IReadOnlyDictionary<string, string> Checked(IReadOnlyDictionary<string, string>? tokens, string where)
    {
        if (tokens is null || tokens.Count == 0) return Empty;
        if (tokens.Count > MaxTokens) throw new DomainException(Texts.T("{0} has more than {1} style tokens.", where, MaxTokens));
        foreach (var (token, value) in tokens)
            if (!IsKnown(token, value))
                throw new DomainException(Values.ContainsKey(token)
                    ? Texts.T("{0}: '{1}' is not a value of the style token '{2}' ({3}).", where, value, token, string.Join(", ", Values[token]))
                    : Texts.T("{0}: '{1}' is not a style token ({2}).", where, token, string.Join(", ", Values.Keys)));
        return new Dictionary<string, string>(tokens, StringComparer.Ordinal);
    }

    public static IReadOnlyDictionary<string, string> Empty { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
}
