using System.Globalization;
using System.Text.Json;

namespace soft.square.net.ContentDesigner.Rendering;

/// <summary>
/// MD3 takedown: an asset value whose file was withdrawn,
/// <c>{ "withdrawn": { "reason", "at" }, "mediaId", "itemId", "width", "height" }</c> (DynamicFields' placeholder; the
/// same rendering as its library: a sized box, localized, no link). <see cref="Key"/> is the value it sits in.
/// </summary>
public sealed record Withdrawn(string Key, int Width, int Height)
{
    /// <summary>Whether a value is a placeholder: an object with a <c>withdrawn</c> member.</summary>
    public static bool Is(JsonElement value) => value.ValueKind == JsonValueKind.Object && value.TryGetProperty("withdrawn", out _);

    /// <summary>The placeholders of a content's values (a list's items each), in the content's order.</summary>
    public static IReadOnlyList<Withdrawn> Of(JsonElement content)
    {
        if (content.ValueKind != JsonValueKind.Object) return [];
        var found = new List<Withdrawn>();
        foreach (var entry in content.EnumerateObject()) found.AddRange(Of(content, entry.Name));
        return found;
    }

    /// <summary>The placeholders of one value of a content.</summary>
    public static IReadOnlyList<Withdrawn> Of(JsonElement content, string key)
    {
        if (content.ValueKind != JsonValueKind.Object || !content.TryGetProperty(key, out var value)) return [];
        IEnumerable<JsonElement> items = value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [value];
        return [.. items.Where(Is).Select(i => From(key, i))];
    }

    private static Withdrawn From(string key, JsonElement value)
    {
        int? Size(string name) =>
            value.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) && n > 0 ? n : null;
        return Size("width") is { } w && Size("height") is { } h ? new(key, w, h) : new(key, 1600, 900);
    }

    private static bool Arabic(string culture) => culture.Split('-')[0].Equals("ar", StringComparison.OrdinalIgnoreCase);

    /// <summary>The box's text in the page's language: Arabic, else English.</summary>
    public static string Label(string culture) => Arabic(culture) ? "صورة محجوبة" : "Image withdrawn";

    public static string Language(string culture) => Arabic(culture) ? culture : "en";

    public static string Direction(string culture) => Arabic(culture) ? "rtl" : "ltr";

    internal string Ratio => string.Create(CultureInfo.InvariantCulture, $"{Width}/{Height}");
}
