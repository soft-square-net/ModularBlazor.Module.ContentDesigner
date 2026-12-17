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
        if (string.IsNullOrWhiteSpace(text)) return L["(empty)"];
        return text.Length > Longest ? text[..Longest] + "…" : text;
    }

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
