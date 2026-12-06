using System.Text.Json;
using soft.square.net.ContentDesigner.Rendering.Model;
using RenderDocument = soft.square.net.ContentDesigner.Rendering.Model.RenderDocument;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// One node of the body tree the Structure panel shows under the <c>body</c> part: a content that shows through the
/// body, or a block nested in one (a section's blocks). <see cref="Select"/> is what selecting it selects: its content
/// (<c>content:{id}</c>), as the canvas does; a nested block that is no content of its own, the content around it.
/// </summary>
public sealed record BodyNode(string NodeId, string Select, string FieldKey, string Label, string? Title, IReadOnlyList<BodyNode> Children);

/// <summary>The body tree of a view (Displays D2): what the <c>body</c> part shows, in reading order, nested as Content holds it.</summary>
public static class BodyTree
{
    public const int MaxDepth = 8;

    /// <summary>The contents no placement of the view names (they show through the body), with their nested blocks.</summary>
    public static IReadOnlyList<BodyNode> Of(DView design, RenderDocument document)
    {
        var named = design.AllPlacements.Where(p => DesignEditor.IsContent(p.Part)).Select(p => p.Part["content:".Length..])
            .ToHashSet(StringComparer.Ordinal);
        return [.. document.Contents.Where(c => !named.Contains(c.Id) && !named.Contains(c.NodeId)).Select(c => Node(c, "content:" + c.Id, 0))];
    }

    private static BodyNode Node(RenderBlock block, string select, int depth) =>
        new(block.NodeId, select, block.FieldKey, RenderMapping.Label(block.FieldKey), TitleOf(block),
            depth >= MaxDepth || block.Children is not { Count: > 0 } children
                ? []
                : [.. children.Select(c => Node(c, NestedBlocks.IsContent(c) ? "content:" + c.Id : select, depth + 1))]);

    /// <summary>A short title for a node: a section's heading, or the first words of its text value.</summary>
    public static string? TitleOf(RenderBlock block)
    {
        if (block.Content.ValueKind != JsonValueKind.Object) return null;
        foreach (var key in new[] { "heading", "title", "headline", "text", "caption", "name" })
            if (block.Content.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text)
                return Short(text);
        return null;
    }

    private static string Short(string text)
    {
        var plain = System.Text.RegularExpressions.Regex.Replace(text, "<[^>]+>", " ").Trim();
        plain = System.Text.RegularExpressions.Regex.Replace(plain, @"\s+", " ");
        return plain.Length <= 40 ? plain : plain[..39] + "…";
    }
}
