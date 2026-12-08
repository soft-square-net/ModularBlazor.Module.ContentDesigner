using System.Text.Json;

namespace soft.square.net.ContentDesigner.Rendering;

/// <summary>
/// Reference values (DynamicFields' post references): each is <c>{ "key": "&lt;post id&gt;", "text": "&lt;headline when
/// picked&gt;" }</c>, the item of Content's <c>content.posts</c> lookup; a multiple value is an array of them.
/// </summary>
public static class References
{
    /// <summary>The post ids and picked headlines of one value, in order; an item without a key is left out.</summary>
    public static IReadOnlyList<(string Key, string Text)> Of(JsonElement values, string key)
    {
        if (values.ValueKind != JsonValueKind.Object || !values.TryGetProperty(key, out var value)) return [];
        var items = value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : Enumerable.Repeat(value, 1);
        var result = new List<(string, string)>();
        foreach (var item in items)
            if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String
                && k.GetString()?.Trim() is { Length: > 0 } id)
                result.Add((id, item.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? id : id));
        return result;
    }
}
