using System.Text.Json;
using System.Text.Json.Nodes;
using soft.square.net.ContentDesigner.Rendering.Model;
using RenderBlock = soft.square.net.ContentDesigner.Rendering.Model.RenderBlock;
using RenderDocument = soft.square.net.ContentDesigner.Rendering.Model.RenderDocument;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>A nested block the canvas marks as selectable: its element is found by <see cref="Node"/>.</summary>
/// <param name="Node">The content tree's node id (the marker on the element).</param>
/// <param name="Id">The selection id (<c>content:{id}</c>).</param>
/// <param name="Key">The text value to edit in place, or null.</param>
public sealed record NestedPart(string Node, string Id, string Type, string Label, string? Key);

/// <summary>
/// Contents that sit inside another (a <c>post.news</c> body holds its heading and paragraphs). They are selected,
/// formatted and edited as any content, but have no placement: they are laid out with their top-level content, and
/// Content owns their order. Their elements come from DynamicFields' display renderer, which writes no id on a child, so
/// the studio gives each child a marker in its style (<see cref="Marked"/>) and the canvas turns it into the selection
/// attributes (module.js, <c>mark</c>).
/// </summary>
public static class NestedBlocks
{
    /// <summary>
    /// The attribute the marker becomes. DynamicFields' renderer writes only the style tokens it knows; this is a
    /// breakpoint of one that no stylesheet reads.
    /// </summary>
    public const string Marker = "data-mb-keyword-link-xl";

    private const string MarkerToken = "keyword-link";

    private const string Prefix = "content:";

    /// <summary>A block that is a content of its own is named by its content id, not by its node id.</summary>
    public static bool IsContent(RenderBlock block) => block.Id != block.NodeId;

    /// <summary>The top-level block that holds a content (itself when it is top-level); null when the post has none.</summary>
    public static RenderBlock? TopOf(RenderDocument? document, string contentId) =>
        document?.Contents.FirstOrDefault(c => Holds(c, contentId));

    private static bool Holds(RenderBlock block, string contentId) =>
        string.Equals(block.Id, contentId, StringComparison.OrdinalIgnoreCase) || (block.Children ?? []).Any(c => Holds(c, contentId));

    /// <summary>Whether a part (<c>content:{id}</c>) is a content inside another one.</summary>
    public static bool IsNested(RenderDocument? document, string? part) =>
        part is not null && part.StartsWith(Prefix, StringComparison.Ordinal)
        && TopOf(document, part[Prefix.Length..]) is { } top && !string.Equals(top.Id, part[Prefix.Length..], StringComparison.OrdinalIgnoreCase);

    /// <summary>The part of the top-level content that holds a part; the part itself when it is not nested.</summary>
    public static string TopPart(RenderDocument? document, string part) =>
        IsNested(document, part) ? Prefix + TopOf(document, part[Prefix.Length..])!.Id : part;

    /// <summary>The nested contents of the post, with the text value each may edit in place.</summary>
    public static IReadOnlyList<NestedPart> Of(RenderDocument document, Func<string, bool>? editable = null)
    {
        var parts = new List<NestedPart>();
        void Walk(RenderBlock block)
        {
            foreach (var child in block.Children ?? [])
            {
                if (IsContent(child))
                {
                    var id = Prefix + child.Id;
                    var key = editable?.Invoke(id) == true ? TextParts.KeyOf(document, id) : null;
                    parts.Add(new(child.NodeId, id, child.FieldKey, RenderMapping.Label(child.FieldKey), key));
                }
                Walk(child);
            }
        }
        foreach (var block in document.Contents) Walk(block);
        return parts;
    }

    /// <summary>A child's style with its node id as the marker (what the style says already stays).</summary>
    public static JsonElement Marked(JsonElement style, string nodeId)
    {
        var values = style.ValueKind == JsonValueKind.Object ? JsonNode.Parse(style.GetRawText())!.AsObject() : [];
        var marked = new JsonObject();
        switch (values[MarkerToken])
        {
            case JsonObject points:
                marked = (JsonObject)points.DeepClone();
                break;
            case JsonValue value:
                marked["base"] = value.DeepClone();
                break;
        }
        marked["xl"] = nodeId;
        values[MarkerToken] = marked;
        return JsonSerializer.SerializeToElement(values);
    }
}
