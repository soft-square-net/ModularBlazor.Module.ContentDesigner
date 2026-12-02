namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// What the canvas toolbar acts on: a placed part as a whole (<see cref="Node"/> null: the placement's tokens), or one
/// node inside a content's display, by the node's id. <see cref="Role"/> is the node's SEO role on the page (title,
/// lead-image, byline, date), which can't be hidden; <see cref="Property"/> the value it shows, if any.
/// </summary>
public sealed record OverrideTarget(string Part, string? Node = null, string? Role = null, string? Property = null)
{
    public bool IsNode => Node is not null;
}

/// <summary>
/// The placement's overrides (SEO rollout wave 7a): the canvas toolbar's edits. An override is set in the current view
/// (the view is detached first, as every per-view edit); with <c>allViews</c> it is set in every view with a design of
/// its own that places the part, and the views that inherit follow. What it holds is Core's
/// <c>{ placement, view, node?, tokens }</c>: the placement's tokens for the block, a <see cref="DNode"/> for a node.
/// </summary>
public static partial class DesignEditor
{
    /// <summary>The roles DynamicFields marks (<c>data-df-role</c>) that the page's SEO needs: never hidden by an override.</summary>
    public static IReadOnlySet<string> SeoRoles { get; } = new HashSet<string>(StringComparer.Ordinal) { "title", "lead-image", "byline", "date" };

    /// <summary>The override tokens of a target in a view (empty when none).</summary>
    public static IReadOnlyDictionary<string, string> OverridesOf(DView design, OverrideTarget target)
    {
        var placement = FindPlacement(design, target.Part);
        var tokens = target.Node is { } node ? placement?.NodeOf(node)?.Tokens : placement?.Tokens;
        return tokens ?? new Dictionary<string, string>();
    }

    /// <summary>Whether the view hides the target (the part, or the node inside it).</summary>
    public static bool HiddenIn(DView design, OverrideTarget target) =>
        FindPlacement(design, target.Part) is { } placement
        && (target.Node is { } node ? placement.NodeOf(node)?.Hidden == true : placement.Hidden);

    /// <summary>
    /// The views an override edit changes: the one being edited, or (all views) each view with its own design that
    /// places the part. Inheriting views follow their source.
    /// </summary>
    public static IReadOnlyList<string> OverrideViews(DViews views, string view, string part, bool allViews)
    {
        if (!allViews) return [view];
        var own = Views.All.Where(v => !views[v].Inherits && FindPlacement(views[v], part) is not null).ToList();
        return own.Count > 0 ? own : [view];
    }

    /// <summary>Sets (or with null removes) one override token of the target, in one view or in all of them.</summary>
    public static DViews SetOverride(DViews views, string view, OverrideTarget target, string token, string? value, bool allViews = false)
    {
        if (target.Node is not null && !IsContent(target.Part))
            throw new EditException(L["Only a content's display has nodes to style."]);
        if (target.Node is not null && token == "level")
            throw new EditException(L["Inside a display the toolbar changes a heading's size and weight, not its level."]);
        if (value is not null && !Tokens.IsOverride(token, value, target.Node is not null))
            throw new EditException(Tokens.PageOnly.Contains(token) && token != Tokens.Weight
                ? L["'{0}' is not a color (#rgb or #rrggbb).", value]
                : L["'{0}' is not a value of the token '{1}'.", value, token]);
        return Across(views, view, target.Part, allViews, p => target.Node is { } node
            ? WithNode(p, node, n => n with { Tokens = With(n.Tokens, token, value) })
            : p with { Tokens = With(p.Tokens, token, value) });
    }

    /// <summary>
    /// Hides the target in this view (or all of them), or shows it again. A node with an SEO role can't be hidden; a
    /// part as a whole is hidden as Properties' "Hidden" does.
    /// </summary>
    public static DViews SetTargetHidden(DViews views, string view, OverrideTarget target, bool hidden, bool allViews = false)
    {
        if (target.Node is null) return Across(views, view, target.Part, allViews, p => p with { Hidden = hidden });
        if (hidden && target.Role is { } role && SeoRoles.Contains(role))
            throw new EditException(L["The title, the lead image, the byline and the date are part of the page's SEO: they can't be hidden."]);
        return Across(views, view, target.Part, allViews, p => WithNode(p, target.Node, n => n with { Hidden = hidden }));
    }

    /// <summary>Removes every override of the target (its tokens; a node's hidden too), in one view or all of them.</summary>
    public static DViews ClearOverrides(DViews views, string view, OverrideTarget target, bool allViews = false) =>
        Across(views, view, target.Part, allViews, p => target.Node is { } node
            ? WithNode(p, node, _ => new DNode(node))
            : p with { Tokens = null });

    /// <summary>
    /// Takes moved overrides off a placement in every view with a design of its own (after "Save to display draft"):
    /// for each view, the tokens of the block (<c>null</c> node) and of nodes that moved, and the nodes whose hiding moved.
    /// </summary>
    public static DViews RemoveMoved(DViews views, string part, IReadOnlyDictionary<string, PromotedView> moved)
    {
        var result = views;
        foreach (var view in Views.All)
        {
            if (views[view].Inherits || !moved.TryGetValue(view, out var gone) || FindPlacement(views[view], part) is null) continue;
            result = SetPlacement(result, view, part, p =>
            {
                var tokens = p.Tokens?.Where(t => !gone.Tokens.Contains(t.Key)).ToDictionary(t => t.Key, t => t.Value, StringComparer.Ordinal);
                var nodes = p.AllNodes.Select(n => n with
                {
                    Tokens = n.Tokens?.Where(t => !(gone.NodeTokens.GetValueOrDefault(n.Node)?.Contains(t.Key) ?? false))
                        .ToDictionary(t => t.Key, t => t.Value, StringComparer.Ordinal) is { Count: > 0 } left ? left : null,
                    Hidden = n.Hidden && !gone.Hidden.Contains(n.Node)
                }).Where(n => !n.IsEmpty).ToList();
                return p with { Tokens = tokens is { Count: > 0 } ? tokens : null, Nodes = nodes.Count > 0 ? nodes : null };
            });
        }
        return result;
    }

    private static DViews Across(DViews views, string view, string part, bool allViews, Func<DPlacement, DPlacement> change)
    {
        var result = views;
        foreach (var target in OverrideViews(views, view, part, allViews)) result = SetPlacement(result, target, part, change);
        return result;
    }

    private static DPlacement WithNode(DPlacement placement, string node, Func<DNode, DNode> change)
    {
        if (string.IsNullOrWhiteSpace(node) || node.Length > 64) throw new EditException(L["This part of the display has no id to style it by."]);
        var nodes = placement.AllNodes.ToList();
        var at = nodes.FindIndex(n => n.Node == node);
        var changed = change(at >= 0 ? nodes[at] : new DNode(node));
        if (changed.Tokens is { Count: 0 }) changed = changed with { Tokens = null };
        if (at >= 0) nodes.RemoveAt(at);
        if (!changed.IsEmpty) nodes.Insert(at >= 0 ? at : nodes.Count, changed);
        return placement with { Nodes = nodes.Count > 0 ? nodes : null };
    }

    private static IReadOnlyDictionary<string, string>? With(IReadOnlyDictionary<string, string>? tokens, string token, string? value)
    {
        var result = new Dictionary<string, string>(tokens ?? new Dictionary<string, string>(), StringComparer.Ordinal);
        if (value is null) result.Remove(token); else result[token] = value;
        return result.Count > 0 ? result : null;
    }
}

/// <summary>What moved from one view's placement into the display draft: block tokens, node tokens by node, hidden nodes.</summary>
public sealed record PromotedView(IReadOnlySet<string> Tokens, IReadOnlyDictionary<string, IReadOnlySet<string>> NodeTokens, IReadOnlySet<string> Hidden);
