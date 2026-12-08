using System.Globalization;
using System.Text;
using soft.square.net.DesignTokens;

namespace soft.square.net.ContentDesigner.Rendering;

/// <summary>
/// Proposal #20's newsroom boxes, as DynamicFields' displays mark them (Rendering 1.0.0-preview.10):
/// <list type="bullet">
/// <item>block.factbox (schema.org <c>WPSideBar</c>): <c>aside[data-df-box=sidebar][aria-label=title]</c> with an
/// <c>h2</c>, the facts as <c>ul[data-df-list] &gt; li</c> and a "Source:" line;</item>
/// <item>block.correction (<c>CorrectionComment</c>): <c>aside[role=note][data-df-box=note][data-df-note=kind]</c> with
/// the kind's label, a <c>&lt;time&gt;</c> and the text.</item>
/// </list>
/// In a preview (the studio's canvas) both are cards (<c>data-df-preview-card</c>). The page's look of them is
/// <see cref="Web"/> (theme tokens, logical properties, so it follows dark mode and mirrors right to left); the AMP page's
/// is in <see cref="Amp.AmpStyles"/>, from the same tokens.
/// </summary>
public static class NewsBoxes
{
    public const string Factbox = "block.factbox";
    public const string Correction = "block.correction";

    /// <summary>The schema.org types DynamicFields marks as boxes.</summary>
    public const string SideBarType = "WPSideBar", CorrectionType = "CorrectionComment";

    /// <summary>The correction's kinds (DynamicFields' <c>StarterFields.CorrectionKinds</c>); any other value is a plain note.</summary>
    public static IReadOnlyList<string> Kinds { get; } = ["correction", "update", "clarification"];

    /// <summary>The box attribute's marker: a page holds a box when its body contains it.</summary>
    public const string Marker = "data-df-box=";

    /// <summary>The kind a correction shows: one of <see cref="Kinds"/>, else "note".</summary>
    public static string KindOf(string? value) => value is not null && Kinds.Contains(value) ? value : "note";

    /// <summary>A kind's label in the page's language (DynamicFields' starter display texts).</summary>
    public static string Label(string kind, string culture) => (kind, Arabic(culture)) switch
    {
        ("correction", false) => "Correction",
        ("correction", true) => "تصحيح",
        ("update", false) => "Update",
        ("update", true) => "تحديث",
        ("clarification", false) => "Clarification",
        ("clarification", true) => "توضيح",
        (_, false) => "Note",
        (_, true) => "ملاحظة"
    };

    public static string SourceLabel(string culture) => Arabic(culture) ? "المصدر:" : "Source:";

    /// <summary>
    /// The box element's own attributes for a block of a schema type (<see cref="SideBarType"/> or
    /// <see cref="CorrectionType"/>), as DynamicFields' DisplayView gives a child block; null for any other type.
    /// </summary>
    public static Dictionary<string, object>? BoxAttributes(string? schemaType, Func<string, string?> text, bool preview)
    {
        var attributes = new Dictionary<string, object>(StringComparer.Ordinal);
        switch (schemaType)
        {
            case SideBarType:
                attributes["data-df-box"] = "sidebar";
                if (text("title") is { Length: > 0 } title) attributes["aria-label"] = title;
                break;
            case CorrectionType:
                attributes["data-df-box"] = "note";
                attributes["role"] = "note";
                attributes["data-df-note"] = KindOf(text("kind"));
                break;
            default:
                return null;
        }
        if (preview) attributes["data-df-preview-card"] = "";
        return attributes;
    }

    /// <summary>The schema type of a starter box field, for a renderer that knows only the key.</summary>
    public static string? SchemaTypeOf(string fieldKey) => fieldKey switch
    {
        Factbox => SideBarType,
        Correction => CorrectionType,
        _ => null
    };

    /// <summary>The colour token of each note kind: a correction the secondary colour, an update the accent, a clarification muted.</summary>
    public static IReadOnlyDictionary<string, string> AccentOf { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["correction"] = "secondary",
        ["update"] = "accent",
        ["clarification"] = "muted",
        ["note"] = "muted"
    };

    /// <summary>The web page's rules, added once to a page that holds a box (<see cref="PageRenderer"/>).</summary>
    public static string Web { get; } = BuildWeb();

    private static string BuildWeb()
    {
        var colors = ThemeColors.Css;
        var muted = ThemeTones.Css["muted"].Bg;
        var css = new StringBuilder();
        // :where() keeps the boxes' own look below the block's tokens (data-mb-tone, data-mb-bg), which win.
        css.Append(":where([data-df-box=sidebar]){display:block;box-sizing:border-box;margin:0 0 1rem;padding:1rem;")
            .Append("border:1px solid var(--mud-palette-lines-default);border-radius:var(--mud-default-borderradius,8px);")
            .Append("background:").Append(muted).Append(";color:").Append(colors["text"].Color).Append('}');
        css.Append("@media (min-width:60rem){[data-df-box=sidebar]{float:inline-end;inline-size:min(20rem,40%);margin-inline-start:1.5rem}}");
        css.Append("[data-df-box=sidebar] h2{margin:0 0 .5rem;font-size:1.125rem;line-height:1.3}");
        css.Append("[data-df-list]{margin:0;padding-inline-start:1.25rem;list-style:disc}[data-df-list] li{margin-block:.25rem}");
        css.Append("[data-df-source]{margin:.5rem 0 0;font-size:.875rem;color:").Append(colors["muted"].Color).Append('}');
        css.Append(":where([data-df-box=note]){display:block;margin:0 0 1rem;padding:.75rem 1rem;border-inline-start:4px solid var(--cd-note-accent);")
            .Append("border-radius:var(--mud-default-borderradius,8px);background:").Append(muted).Append(";color:").Append(colors["text"].Color).Append('}');
        foreach (var (kind, token) in AccentOf) css.Append("[data-df-note=").Append(kind).Append("]{--cd-note-accent:").Append(colors[token].Color).Append('}');
        css.Append("[data-df-box=note] p{margin:0}[data-df-note-head]{display:flex;flex-wrap:wrap;gap:.25rem .5rem;margin-block-end:.25rem;font-size:.875rem}");
        // The accent marks the edge only: the label stays in the text colour, readable on every accent.
        css.Append("[data-df-note-label]{font-weight:700}[data-df-box=note] time{color:").Append(colors["muted"].Color).Append('}');
        return css.ToString();
    }

    /// <summary>A block's first text of a value (its content JSON), for a host that has no <see cref="BlockContext"/>.</summary>
    public static string? TextOf(System.Text.Json.JsonElement content, string key) =>
        BlockContext.ValueTexts(content, key) is { Count: > 0 } texts ? texts[0] : null;

    private static bool Arabic(string culture) => culture.Split('-')[0].Equals("ar", StringComparison.OrdinalIgnoreCase);

    /// <summary>A date value (yyyy-MM-dd) as the page's language writes it; the value itself when it is not a date.</summary>
    public static string DateText(string value, CultureInfo culture) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date.ToDateTime(TimeOnly.MinValue).ToString("D", culture)
            : value;
}
