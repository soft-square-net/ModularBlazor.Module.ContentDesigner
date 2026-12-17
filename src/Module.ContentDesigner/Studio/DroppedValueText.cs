using System.Text.Encodings.Web;
using System.Text.Json;
using static soft.square.net.Module.ContentDesigner.ModuleTexts;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>What a value holds, as text for the studio. For values whose field is gone, so nothing knows how to show them.</summary>
public static class DroppedValueText
{
    private const int Longest = 600;
    private static readonly JsonSerializerOptions Readable = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Of(JsonElement value)
    {
        var text = Plain(value);
        return string.IsNullOrWhiteSpace(text) ? L["(empty)"] : Shortened(text);
    }

    /// <summary>What a style is set to: its token, or a responsive style's token per width ("base: full, md: half").</summary>
    public static string OfStyle(JsonElement value)
    {
        var text = value.ValueKind == JsonValueKind.Object
            ? string.Join(", ", value.EnumerateObject().Select(width => $"{width.Name}: {Plain(width.Value)}"))
            : Plain(value);
        return string.IsNullOrWhiteSpace(text) ? L["(not set)"] : Shortened(text);
    }

    private static string Shortened(string text) => text.Length > Longest ? text[..Longest] + "…" : text;

    private static string Plain(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() ?? "",
        JsonValueKind.Null or JsonValueKind.Undefined => "",
        JsonValueKind.Array => string.Join(", ", value.EnumerateArray().Select(Plain)),
        // A picked item ({ key, text }) reads as its text.
        JsonValueKind.Object when value.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String => t.GetString() ?? "",
        JsonValueKind.Object => JsonSerializer.Serialize(value, Readable),
        _ => value.GetRawText()
    };
}
