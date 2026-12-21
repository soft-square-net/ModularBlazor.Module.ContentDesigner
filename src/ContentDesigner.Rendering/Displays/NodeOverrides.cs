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

    /// <summary>
    /// The display as a served page shows it: the nodes every view hides are left out (views that hide different nodes get
    /// a page each, <see cref="PageDisplays.Look"/>), and each node's tokens are written per breakpoint, the display's own
    /// where a view changes nothing.
    /// </summary>
    public static ResolvedDisplay Apply(ResolvedDisplay display, IReadOnlyList<ViewNodes> views)
    {
        if (views.Count == 0) return display;
        var hidden = views.Select(v => v.Nodes.Where(n => n.Hidden).Select(n => n.Node))
            .Aggregate((all, next) => all.Intersect(next, StringComparer.Ordinal)).ToHashSet(StringComparer.Ordinal);
        var tokens = views.SelectMany(v => v.Nodes).Where(n => n.Tokens is { Count: > 0 }).Select(n => n.Node).ToHashSet(StringComparer.Ordinal);

        DisplayNode Map(DisplayNode node)
        {
            var changed = node with { Nodes = node.Nodes is { } children ? [.. children.Select(Map)] : null };
            if (node.Id is not { } id || !tokens.Contains(id)) return changed;
            var merged = new Dictionary<string, JsonElement>(node.Tokens ?? new Dictionary<string, JsonElement>(), StringComparer.Ordinal);
            var perView = views.Select(v => (v.Breakpoint, Tokens: v.Nodes.FirstOrDefault(n => n.Node == id)?.Tokens)).ToList();
            foreach (var token in perView.SelectMany(v => v.Tokens?.Keys ?? []).Distinct(StringComparer.Ordinal))
                merged[token] = Responsive([.. perView.Select(v => (v.Breakpoint, v.Tokens?.GetValueOrDefault(token)))],
                    merged.TryGetValue(token, out var own) ? own : default);
            return changed with { Tokens = merged };
        }
        DisplayNode? Whole(DisplayNode? tree) => tree is null ? null : Map(Without(tree, hidden));
        var trees = display.Trees;
        return display with
        {
            Trees = new DisplayTrees(Whole(trees.Default)!, Whole(trees.Mobile), Whole(trees.Tablet), Whole(trees.Desktop), trees.Amp)
        };
    }

    /// <summary>A tree without the nodes hidden in it (by id), and what is inside them; without its root, an empty one.</summary>
    public static DisplayNode Without(DisplayNode tree, IReadOnlySet<string> hidden)
    {
        if (hidden.Count == 0) return tree;
        if (tree.Id is { } id && hidden.Contains(id)) return new DisplayNode { Kind = "stack", Nodes = [] };
        return tree.Nodes is not { Count: > 0 } nodes ? tree
            : tree with { Nodes = [.. nodes.Where(n => n.Id is not { } at || !hidden.Contains(at)).Select(n => Without(n, hidden))] };
    }

    /// <summary>A token's value per breakpoint (<c>{ "base": …, "md": … }</c>), or the one value every view gives it.</summary>
    private static JsonElement Responsive(IReadOnlyList<(int Breakpoint, string? Value)> views, JsonElement own)
    {
        if (views[0].Value is { } first && views.All(v => v.Value == first)) return JsonSerializer.SerializeToElement(first);
        string? Own(int breakpoint)
        {
            if (own.ValueKind == JsonValueKind.String) return own.GetString();
            if (own.ValueKind != JsonValueKind.Object) return null;
            string? inForce = null;
            for (var bp = 0; bp <= breakpoint; bp++)
                if (own.TryGetProperty(Name(bp), out var at) && at.ValueKind == JsonValueKind.String) inForce = at.GetString();
            return inForce;
        }
        var values = new SortedDictionary<int, string>();
        // The display's own steps stay, but for the views that override it.
        for (var bp = 0; bp < TokenMap.Breakpoints.Count; bp++)
        {
            var view = views.LastOrDefault(v => v.Breakpoint <= bp);
            if ((view.Value ?? Own(bp)) is { } value) values[bp] = value;
        }
        var steps = new Dictionary<string, string>(StringComparer.Ordinal);
        string? current = null;
        foreach (var (bp, value) in values)
        {
            if (value == current) continue;
            steps[Name(bp)] = current = value;
        }
        return JsonSerializer.SerializeToElement(steps);
    }

    private static string Name(int breakpoint) => breakpoint == TokenMap.Base ? "base" : TokenMap.Breakpoints[breakpoint];
}

/// <summary>The node overrides one web view gives a placement, and the breakpoint that view starts at (<see cref="TokenMap.Breakpoints"/>).</summary>
public sealed record ViewNodes(int Breakpoint, IReadOnlyList<Model.RenderNodeOverride> Nodes);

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
