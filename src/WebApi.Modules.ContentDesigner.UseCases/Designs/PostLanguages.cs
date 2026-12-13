using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

/// <summary>
/// The post's languages as the studio shows and edits them. Content keeps a post's document in its own language and each
/// other language as an overlay (node id → key → text); the studio reads the document with the overlay of the culture it
/// shows, and a text edited then is saved to that overlay, never over the original. The rules are Content's own
/// (<c>PostTranslationRules</c>): the culture, then its parents, and a value without a translation shows the original.
/// </summary>
public static class PostLanguages
{
    /// <summary>The overlay's node id of the document's root.</summary>
    public const string RootId = "$root";

    /// <summary>The overlays to read <paramref name="culture"/> in, best first; empty when the post has none for it.</summary>
    public static IReadOnlyList<PostOverlay> Chain(ContentPost post, string? culture)
    {
        var chain = new List<PostOverlay>();
        for (var tag = culture?.Trim() ?? ""; tag.Length > 0; tag = tag.LastIndexOf('-') is var dash and > 0 ? tag[..dash] : "")
            if (post.Overlays.FirstOrDefault(o => string.Equals(o.Language, tag, StringComparison.OrdinalIgnoreCase)) is { } match && !chain.Contains(match))
                chain.Add(match);
        return chain;
    }

    /// <summary>The post with its document (and title) as read in <paramref name="culture"/>; the post itself when it has no overlay for it.</summary>
    public static ContentPost In(this ContentPost post, string? culture)
    {
        var chain = Chain(post, culture);
        if (chain.Count == 0 || post.Document.ValueKind != JsonValueKind.Object) return post;
        var document = JsonNode.Parse(post.Document.GetRawText())!.AsObject();
        Apply(document, RootId, chain);
        var shown = JsonSerializer.SerializeToElement(document);
        var title = TextOf(PostDocuments.Root(shown), "headline") ?? TextOf(PostDocuments.Root(shown), "title");
        return post with { Document = shown, Title = title ?? post.Title };
    }

    /// <summary>A node's values with the chain's texts in place of the original ones.</summary>
    public static JsonElement Values(JsonElement content, string nodeId, IReadOnlyList<PostOverlay> chain)
    {
        if (content.ValueKind != JsonValueKind.Object || chain.Count == 0) return content;
        var values = JsonNode.Parse(content.GetRawText())!.AsObject();
        Merge(values, nodeId, chain);
        return JsonSerializer.SerializeToElement(values);
    }

    /// <summary>A node's original values: the root's, or those of the document's node with that id.</summary>
    public static JsonElement Source(JsonElement document, string nodeId)
    {
        if (nodeId == RootId) return PostDocuments.Root(document);
        foreach (var child in PostDocuments.Children(document))
        {
            if (child.TryGetProperty("nodeId", out var id) && id.ValueKind == JsonValueKind.String && id.GetString() == nodeId)
                return PostDocuments.Root(child);
            if (Source(child, nodeId) is { ValueKind: JsonValueKind.Object } found) return found;
        }
        return default;
    }

    /// <summary>Whether a value holds text Content can translate: a text, or a list of texts.</summary>
    public static bool HasText(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!.Trim().Length > 0,
        JsonValueKind.Array => value.GetArrayLength() > 0 && value.EnumerateArray().All(i => i.ValueKind == JsonValueKind.String),
        _ => false
    };

    /// <summary>DynamicFields' hash of the original a translation was made from (16 hex digits of SHA-256).</summary>
    public static string SourceHash(JsonElement source)
    {
        var canonical = source.ValueKind == JsonValueKind.String ? "s:" + source.GetString() : "j:" + JsonSerializer.Serialize(source);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))[..16];
    }

    /// <summary>
    /// The overlay's nodes with one node's values changed: a value sets the translation of its key, null removes it (the
    /// original shows again). A node left without values is dropped.
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, OverlayText>> With(PostOverlay overlay, string nodeId,
        IReadOnlyDictionary<string, OverlayText?> changes)
    {
        var nodes = new Dictionary<string, IReadOnlyDictionary<string, OverlayText>>(overlay.Nodes, StringComparer.Ordinal);
        var values = nodes.TryGetValue(nodeId, out var had)
            ? new Dictionary<string, OverlayText>(had, StringComparer.Ordinal)
            : new Dictionary<string, OverlayText>(StringComparer.Ordinal);
        foreach (var (key, text) in changes)
            if (text is null) values.Remove(key);
            else values[key] = text;
        if (values.Count == 0) nodes.Remove(nodeId);
        else nodes[nodeId] = values;
        return nodes;
    }

    private static void Apply(JsonObject node, string id, IReadOnlyList<PostOverlay> chain)
    {
        if (node["content"] is JsonObject content) Merge(content, id, chain);
        if (node["children"] is not JsonArray children) return;
        foreach (var child in children.OfType<JsonObject>())
            Apply(child, child["nodeId"] is JsonValue value && value.TryGetValue<string>(out var nodeId) ? nodeId : "", chain);
    }

    private static void Merge(JsonObject content, string id, IReadOnlyList<PostOverlay> chain)
    {
        foreach (var key in content.Select(p => p.Key).ToList())
        {
            var source = JsonSerializer.SerializeToElement(content[key]);
            if (!HasText(source)) continue;
            foreach (var overlay in chain)
                if (overlay.Nodes.TryGetValue(id, out var values) && values.TryGetValue(key, out var text) && text.Value.ValueKind == source.ValueKind)
                {
                    content[key] = JsonNode.Parse(text.Value.GetRawText());
                    break;
                }
        }
    }

    private static string? TextOf(JsonElement values, string key) =>
        values.ValueKind == JsonValueKind.Object && values.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(v.GetString())
            ? v.GetString()
            : null;
}
