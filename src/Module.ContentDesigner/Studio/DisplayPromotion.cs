using System.Text.Json.Nodes;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>An override "Save to display draft" left on the placement, and why.</summary>
public sealed record KeptOverride(string View, string? Node, string? Token, string Reason);

/// <summary>What "Save to display draft" makes: the display's new trees, what moved per view, and what stayed.</summary>
public sealed record PromotionResult(JsonObject Trees, IReadOnlyDictionary<string, PromotedView> Moved, IReadOnlyList<KeptOverride> Kept)
{
    /// <summary>Whether anything moved into the display.</summary>
    public bool Changed => Moved.Values.Any(m => m.Tokens.Count > 0 || m.NodeTokens.Count > 0 || m.Hidden.Count > 0);
}

/// <summary>
/// "Save to display draft" (SEO rollout wave 7a), pure: moves a placement's overrides into its display's trees (DynamicFields'
/// JSON: <c>{ default, mobile?, tablet?, desktop?, amp? }</c>, each a node with <c>id</c>, <c>tokens</c> and
/// <c>children</c>), so every page showing the display gets them once the draft is published.
/// <list type="bullet">
/// <item>The block's own tokens go on the tree's root node; a node's tokens on that node (by id); a hidden node leaves
/// the tree.</item>
/// <item>When every view has the same overrides, they go into every tree the display has. When views differ, each view
/// gets a device tree of its own (a copy of the tree it showed, when it had none) with its own overrides, so no view
/// changes another's look.</item>
/// <item>What a display can't hold stays on the placement: weight and custom colors (the shared style vocabulary has
/// none yet), <c>level</c> (a display can't set a level), the whole display hidden, and nodes a tree doesn't have.</item>
/// </list>
/// </summary>
public static class DisplayPromotion
{
    /// <summary>The device tree a view edits and shows (DynamicFields' devices).</summary>
    public static string DeviceOf(string view) => view switch
    {
        Views.Mobile => "mobile",
        Views.Tablet => "tablet",
        Views.Desktop => "desktop",
        Views.Amp => "amp",
        _ => "default"
    };

    /// <summary>The tree key a device shows: its own, else the nearest (AMP → Mobile → Default; Tablet → Desktop → Default).</summary>
    public static string SourceTree(JsonObject trees, string device)
    {
        bool Has(string key) => trees[key] is JsonObject;
        return device switch
        {
            "amp" => Has("amp") ? "amp" : Has("mobile") ? "mobile" : "default",
            "mobile" => Has("mobile") ? "mobile" : "default",
            "tablet" => Has("tablet") ? "tablet" : Has("desktop") ? "desktop" : "default",
            "desktop" => Has("desktop") ? "desktop" : "default",
            _ => "default"
        };
    }

    /// <summary>The tokens a display's tree can't take (they stay on the page).</summary>
    public static bool StaysOnPage(string token, bool root) => Tokens.PageOnly.Contains(token) || (root && token == "level");

    /// <param name="trees">The display's trees, as DynamicFields holds them (not changed: the result has a copy).</param>
    /// <param name="placementIn">The placement as each view shows it; null for a view that doesn't show this display (not
    /// placed there, or through another display), which takes no part.</param>
    /// <param name="sourceOf">The view whose own design a view shows (inheritance): moved overrides are taken off there only
    /// when they moved for every view showing it.</param>
    public static PromotionResult Promote(JsonObject trees, Func<string, DPlacement?> placementIn, Func<string, string>? sourceOf = null)
    {
        sourceOf ??= v => v;
        var result = (JsonObject)trees.DeepClone();
        var kept = new List<KeptOverride>();
        // The views that show this display; the others (not placed there, or through another display) take no part.
        var showing = Views.All.Select(v => (View: v, Placement: placementIn(v))).Where(x => x.Placement is not null).ToList();
        var wanted = showing.ToDictionary(x => x.View, x => Wanted(x.Placement, x.View, kept));
        var perView = new Dictionary<string, Applied>();

        if (wanted.Values.Select(w => w.Key).Distinct().Count() <= 1)
        {
            // One look everywhere: into every tree the display has.
            if (wanted.Count > 0)
            {
                var same = wanted.Values.First();
                var byTree = new Dictionary<string, Applied>();
                foreach (var (key, tree) in result.ToList())
                    if (tree is JsonObject node) byTree[key] = Apply(node, same);
                foreach (var view in wanted.Keys)
                    perView[view] = byTree.GetValueOrDefault(SourceTree(trees, DeviceOf(view))) ?? Applied.None;
            }
        }
        else
        {
            // Views differ: each gets its own device tree, copied from what it showed, with its own overrides.
            foreach (var view in wanted.Keys)
            {
                var device = DeviceOf(view);
                if (result[device] is not JsonObject)
                    result[device] = trees[SourceTree(trees, device)]?.DeepClone() ?? new JsonObject { ["kind"] = "stack" };
            }
            foreach (var view in wanted.Keys) perView[view] = Apply((JsonObject)result[DeviceOf(view)]!, wanted[view]);
        }

        foreach (var (view, want) in wanted)
            foreach (var node in want.Nodes.Keys.Where(n => !perView[view].Found.Contains(n)))
                kept.Add(new(view, node, null, L["The display has no part '{0}' in this view's tree.", node]));

        // Take an override off a design only when it moved for every view that shows that design.
        var moved = new Dictionary<string, PromotedView>();
        foreach (var group in wanted.Keys.GroupBy(sourceOf))
        {
            var views = group.ToList();
            var tokens = Intersect(views.Select(v => perView[v].Tokens));
            var hidden = Intersect(views.Select(v => perView[v].Hidden));
            var nodeIds = Intersect(views.Select(v => (IReadOnlySet<string>)perView[v].NodeTokens.Keys.ToHashSet(StringComparer.Ordinal)));
            var nodeTokens = nodeIds.ToDictionary(n => n, n => Intersect(views.Select(v => perView[v].NodeTokens[n])), StringComparer.Ordinal);
            moved[group.Key] = new PromotedView(tokens, nodeTokens, hidden);
        }
        return new PromotionResult(result, moved, [.. kept.Distinct()]);
    }

    // ───────────── one view's overrides ─────────────

    private sealed record Want(IReadOnlyDictionary<string, string> Root, IReadOnlyDictionary<string, (IReadOnlyDictionary<string, string> Tokens, bool Hidden)> Nodes)
    {
        /// <summary>A canonical text of the overrides, to compare views.</summary>
        public string Key { get; } =
            string.Join(";", Root.OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => $"{t.Key}={t.Value}")) + "|"
            + string.Join(";", Nodes.OrderBy(n => n.Key, StringComparer.Ordinal).Select(n =>
                $"{n.Key}:{n.Value.Hidden}:{string.Join(",", n.Value.Tokens.OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => $"{t.Key}={t.Value}"))}"));
    }

    private static Want Wanted(DPlacement? placement, string view, List<KeptOverride> kept)
    {
        var root = new Dictionary<string, string>(StringComparer.Ordinal);
        var nodes = new Dictionary<string, (IReadOnlyDictionary<string, string>, bool)>(StringComparer.Ordinal);
        if (placement is null) return new(root, nodes);
        foreach (var (token, value) in placement.Tokens ?? new Dictionary<string, string>())
            if (StaysOnPage(token, root: true)) kept.Add(new(view, null, token, Reason(token)));
            else root[token] = value;
        foreach (var node in placement.AllNodes)
        {
            var tokens = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (token, value) in node.Tokens ?? new Dictionary<string, string>())
                if (StaysOnPage(token, root: false)) kept.Add(new(view, node.Node, token, Reason(token)));
                else tokens[token] = value;
            if (tokens.Count > 0 || node.Hidden) nodes[node.Node] = (tokens, node.Hidden);
        }
        return new(root, nodes);
    }

    private static string Reason(string token) => token == "level"
        ? L["A display can't set a heading's level."]
        : L["Displays have no weight or custom color yet: it stays on this page."];

    // ───────────── into a tree ─────────────

    private sealed record Applied(IReadOnlySet<string> Tokens, IReadOnlyDictionary<string, IReadOnlySet<string>> NodeTokens, IReadOnlySet<string> Hidden, IReadOnlySet<string> Found)
    {
        public static Applied None { get; } = new(new HashSet<string>(), new Dictionary<string, IReadOnlySet<string>>(), new HashSet<string>(), new HashSet<string>());
    }

    private static Applied Apply(JsonObject tree, Want wanted)
    {
        SetTokens(tree, wanted.Root);
        var nodeTokens = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (id, (tokens, hide)) in wanted.Nodes)
        {
            var (node, parent) = Find(tree, id, null);
            if (node is null) continue;
            found.Add(id);
            SetTokens(node, tokens);
            if (tokens.Count > 0) nodeTokens[id] = tokens.Keys.ToHashSet(StringComparer.Ordinal);
            if (hide && parent?["children"] is JsonArray children)
            {
                children.Remove(node);
                hidden.Add(id);
            }
        }
        return new(wanted.Root.Keys.ToHashSet(StringComparer.Ordinal), nodeTokens, hidden, found);
    }

    private static void SetTokens(JsonObject node, IReadOnlyDictionary<string, string> tokens)
    {
        if (tokens.Count == 0) return;
        if (node["tokens"] is not JsonObject own) node["tokens"] = own = [];
        foreach (var (token, value) in tokens) own[token] = value;
    }

    /// <summary>The node with the id and the node holding it (null for the root), depth first.</summary>
    public static (JsonObject? Node, JsonObject? Parent) Find(JsonObject tree, string id, JsonObject? parent)
    {
        if (tree["id"]?.GetValueKind() == System.Text.Json.JsonValueKind.String && (string?)tree["id"] == id) return (tree, parent);
        if (tree["children"] is JsonArray children)
            foreach (var child in children.OfType<JsonObject>())
                if (Find(child, id, tree) is { Node: not null } hit) return hit;
        return (null, null);
    }

    private static IReadOnlySet<string> Intersect(IEnumerable<IReadOnlySet<string>> sets)
    {
        HashSet<string>? all = null;
        foreach (var set in sets)
            if (all is null) all = new HashSet<string>(set, StringComparer.Ordinal);
            else all.IntersectWith(set);
        return all ?? [];
    }
}
