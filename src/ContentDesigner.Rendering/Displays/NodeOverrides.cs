using System.Text.Json;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Model;

namespace soft.square.net.ContentDesigner.Rendering.Displays;

/// <summary>A placement's node tokens put into a display (SEO rollout wave 7a): the display → its device tree → the placement's.</summary>
public static class NodeOverrides
{
    /// <summary>The display with the tokens of each node id merged into its nodes (every tree), so DynamicFields writes them as its own.</summary>
    public static ResolvedDisplay Apply(ResolvedDisplay display, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? byNode)
    {
        if (byNode is null || byNode.Values.All(t => t.Count == 0)) return display;
        DisplayNode? Map(DisplayNode? node)
        {
            if (node is null) return null;
            var changed = node with { Nodes = node.Nodes is { } children ? [.. children.Select(c => Map(c)!)] : null };
            if (node.Id is not { } id || !byNode.TryGetValue(id, out var tokens) || tokens.Count == 0) return changed;
            var merged = new Dictionary<string, JsonElement>(node.Tokens ?? new Dictionary<string, JsonElement>(), StringComparer.Ordinal);
            foreach (var (token, value) in tokens) merged[token] = JsonSerializer.SerializeToElement(value);
            return changed with { Tokens = merged };
        }
        var trees = display.Trees;
        return display with
        {
            Trees = new DisplayTrees(Map(trees.Default)!, Map(trees.Mobile), Map(trees.Tablet), Map(trees.Desktop), Map(trees.Amp))
        };
    }
}

/// <summary>
/// A render catalog that answers one display (a field version and key) from a function of the real one: the
/// placement's node overrides, or the display being edited in the studio. Everything else is the inner catalog's.
/// </summary>
public sealed class OverrideCatalog(IRenderCatalog inner, string field, int version, string display, Func<ResolvedDisplay?, ResolvedDisplay?> map) : IRenderCatalog
{
    private ResolvedDisplay? _from;
    private ResolvedDisplay? _mapped;
    private bool _done;

    public RenderField? Field(string key, int fieldVersion) => inner.Field(key, fieldVersion);

    public ResolvedDisplay? Display(string fieldKey, int fieldVersion, string key)
    {
        var real = inner.Display(fieldKey, fieldVersion, key);
        if (fieldKey != field || fieldVersion != version || key != display) return real;
        if (!_done || !ReferenceEquals(real, _from))
        {
            (_from, _mapped, _done) = (real, map(real), true);
        }
        return _mapped;
    }
}
