namespace soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;

/// <summary>
/// The tokens a placement's <b>overrides</b> may set (the canvas toolbar, SEO rollout wave 7a): the
/// <see cref="StyleTokens"/> tokens. <c>weight</c> (<c>normal</c>, <c>bold</c>) is one of them since 2026-12-08 (the shared
/// vocabulary, MudTail's design-tokens.json); before, only a page could set it. Colors are theme tokens only
/// (<c>foreground</c>, <c>background</c>, <c>tone</c>): the raw <c>color</c> and <c>color-dark</c> a page once set are gone
/// (2026-12-08; <see cref="PageColors"/> migrates stored ones).
/// A node override inside a display (<see cref="NodeOverride"/>) may not set <c>level</c>: the toolbar changes a
/// heading's size and weight, never its level (the outline's SEO).
/// </summary>
public static class OverrideTokens
{
    public const string Weight = "weight";
    public const string Level = "level";

    /// <summary>
    /// The tokens a page may set on any block, whatever its field's styles allow: <c>weight</c>, which pages set before
    /// fields could list it, so stored designs stay valid.
    /// </summary>
    public static IReadOnlySet<string> AnyField { get; } = new HashSet<string>(StringComparer.Ordinal) { Weight };

    /// <summary>Whether an override may set the token to the value (a node's override never sets <c>level</c>).</summary>
    public static bool IsKnown(string token, string value, bool node = false) =>
        !(node && token == Level)
        && StyleTokens.IsKnown(token, value);

    /// <summary>Throws when an override's tokens are not ones the canvas can apply.</summary>
    public static IReadOnlyDictionary<string, string> Checked(IReadOnlyDictionary<string, string>? tokens, string where, bool node = false)
    {
        if (tokens is null || tokens.Count == 0) return StyleTokens.Empty;
        if (tokens.Count > StyleTokens.MaxTokens) throw new DomainException($"{where} has more than {StyleTokens.MaxTokens} style tokens.");
        foreach (var (token, value) in tokens)
        {
            if (IsKnown(token, value, node)) continue;
            if (node && token == Level) throw new DomainException($"{where}: an override inside a display can't change a heading's level, only its size and weight.");
            if (PageColors.IsLegacy(token)) throw new DomainException($"{where}: '{token}' is gone: colors are theme tokens only (foreground, background, tone).");
            var values = StyleTokens.Values.GetValueOrDefault(token);
            throw new DomainException(values is not null
                ? $"{where}: '{value}' is not a value of the style token '{token}' ({string.Join(", ", values)})."
                : $"{where}: '{token}' is not a style token ({string.Join(", ", StyleTokens.Values.Keys)}).");
        }
        return new Dictionary<string, string>(tokens, StringComparer.Ordinal);
    }
}
