namespace soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;

/// <summary>What happened to a region, a placement, a node override or a view (<see cref="DesignChange.Op"/>).</summary>
public static class DesignChangeOps
{
    /// <summary>A region was added, a part placed, a node override made.</summary>
    public const string Added = "added";

    /// <summary>A region was removed, a part taken out of the view, a node override dropped.</summary>
    public const string Removed = "removed";

    /// <summary>A region or a placement went to another region, or to another place among its region's children.</summary>
    public const string Moved = "moved";

    /// <summary>The view hides it now.</summary>
    public const string Hidden = "hidden";

    /// <summary>The view shows it again.</summary>
    public const string Shown = "shown";

    /// <summary>One of its settings changed: <see cref="DesignChange.Property"/> names which.</summary>
    public const string Changed = "changed";
}

/// <summary>What a change is about (<see cref="DesignChange.Target"/>).</summary>
public static class DesignTargets
{
    /// <summary>The view itself (what it inherits).</summary>
    public const string View = "view";

    /// <summary>A section, row or column: <see cref="DesignChange.Id"/> is the region id.</summary>
    public const string Region = "region";

    /// <summary>A placed part: <see cref="DesignChange.Id"/> is the part (<c>prop:headline</c>, <c>content:…</c>).</summary>
    public const string Placement = "placement";

    /// <summary>A node override inside a content's display: <see cref="DesignChange.Id"/> is the part, <see cref="DesignChange.Node"/> the node.</summary>
    public const string Node = "node";
}

/// <summary>The settings a <see cref="DesignChangeOps.Changed"/> names (<see cref="DesignChange.Property"/>).</summary>
public static class DesignProperties
{
    /// <summary>The view a view is Linked to (null: its own design).</summary>
    public const string Inherits = "inherits";

    /// <summary>The base an Own view was copied from (null: none), and its version (<see cref="DesignChange.Before"/> and <see cref="DesignChange.After"/> are the views' keys).</summary>
    public const string Base = "base";
    public const string Kind = "kind";
    public const string Span = "span";
    public const string Tokens = "tokens";
    public const string Display = "display";
    public const string BlockTemplate = "blockTemplate";
}

/// <summary>Where a region or a placement sits: its parent region (null: the view's top) and its place among the parent's children, from 0.</summary>
public sealed record DesignPosition(string? Parent, int Index);

/// <summary>One style token that changed; null before: it was added, null after: it was removed.</summary>
public sealed record TokenChange(string Token, string? Before, string? After);

/// <summary>
/// One change in one view. <see cref="Before"/> and <see cref="After"/> are the setting's values as text (a span, a
/// display key — null meaning the field's default display —, a region kind, the view inherited — null meaning the view's
/// own design). <see cref="From"/> and <see cref="To"/> are positions (a move; an addition has only <see cref="To"/>, a
/// removal only <see cref="From"/>). <see cref="Tokens"/> lists the tokens of a <see cref="DesignProperties.Tokens"/> change.
/// </summary>
public sealed record DesignChange(
    string Op,
    string Target,
    string Id,
    string? Property = null,
    string? Before = null,
    string? After = null,
    DesignPosition? From = null,
    DesignPosition? To = null,
    IReadOnlyList<TokenChange>? Tokens = null,
    string? Node = null);

/// <summary>
/// The changes of one view (its key: mobile, tablet, desktop, amp). A view Linked to the same view in both designs
/// (<see cref="InheritsFrom"/>, that view's key) has no changes of its own: it shows the other view's. <see cref="Mode"/>
/// (<c>linked</c> or <c>own</c>) and <see cref="Base"/> (a view's key) are the view's after the change.
/// </summary>
public sealed record ViewDiff(string View, string? InheritsFrom, IReadOnlyList<DesignChange> Changes, string? Mode = null, string? Base = null)
{
    public bool Changed => Changes.Count > 0;
}

/// <summary>The changes between two designs: the format, then each view (Mobile, Tablet, Desktop, AMP).</summary>
public sealed record DesignViewsDiff(string? FormatBefore, string? FormatAfter, IReadOnlyList<ViewDiff> Views)
{
    public bool FormatChanged => FormatBefore != FormatAfter;
    public bool Changed => FormatChanged || Views.Any(v => v.Changed);
}

/// <summary>
/// Compares two designs view by view, the way an editor reads a change: regions and placements added, removed, moved
/// (to another region, or to another place among the same children: a part that only shifted because another one came
/// or went does not count as moved), hidden or shown, spans, tokens, the display a content shows through, its node
/// overrides, and what a view inherits.
/// </summary>
public static class DesignDiffer
{
    public static DesignViewsDiff Compare(DesignViews before, DesignViews after) =>
        new(before.Format, after.Format, [.. ViewKinds.All.Select(v => Compare(v, before, after))]);

    public static ViewDiff Compare(ViewKind view, DesignViews before, DesignViews after)
    {
        var changes = new List<DesignChange>();
        var now = after[view];
        var mode = (now.IsLinked ? ViewMode.Linked : ViewMode.Own).ToString().ToLowerInvariant();
        var (from, to) = (before[view].LinkedTo, now.LinkedTo);
        if (from != to)
            changes.Add(new DesignChange(DesignChangeOps.Changed, DesignTargets.View, view.Key(), DesignProperties.Inherits, from?.Key(), to?.Key()));
        else if (from is not null) return new ViewDiff(view.Key(), from.Value.Key(), [], mode, from.Value.Key());
        var (baseBefore, baseAfter) = (before[view].IsLinked ? null : before[view].Base, now.IsLinked ? null : now.Base);
        if (from is null && to is null && baseBefore != baseAfter)
            changes.Add(new DesignChange(DesignChangeOps.Changed, DesignTargets.View, view.Key(), DesignProperties.Base, baseBefore?.Key(), baseAfter?.Key()));
        changes.AddRange(Compare(Resolved(before, view), Resolved(after, view)));
        return new ViewDiff(view.Key(), null, changes, mode, (to ?? baseAfter)?.Key());
    }

    /// <summary>The view as it shows; a design whose inheritance is broken shows nothing.</summary>
    private static ViewDesign Resolved(DesignViews views, ViewKind view)
    {
        try { return views.Resolve(view); }
        catch (DomainException) { return new ViewDesign(); }
    }

    /// <summary>The changes between two views' own designs.</summary>
    public static IReadOnlyList<DesignChange> Compare(ViewDesign before, ViewDesign after)
    {
        var changes = new List<DesignChange>();
        var oldPlaces = Places(before);
        var newPlaces = Places(after);
        var moved = Moved(oldPlaces, newPlaces);

        var oldRegions = before.AllRegions.ToDictionary(r => r.Id, StringComparer.Ordinal);
        var newRegions = after.AllRegions.ToDictionary(r => r.Id, StringComparer.Ordinal);
        foreach (var region in before.AllRegions.Where(r => !newRegions.ContainsKey(r.Id)))
            changes.Add(new DesignChange(DesignChangeOps.Removed, DesignTargets.Region, region.Id, From: oldPlaces[RegionKey(region.Id)]));
        foreach (var region in after.AllRegions)
        {
            var key = RegionKey(region.Id);
            if (!oldRegions.TryGetValue(region.Id, out var old))
            {
                changes.Add(new DesignChange(DesignChangeOps.Added, DesignTargets.Region, region.Id, After: region.Kind.ToString().ToLowerInvariant(), To: newPlaces[key]));
                continue;
            }
            if (moved.Contains(key))
                changes.Add(new DesignChange(DesignChangeOps.Moved, DesignTargets.Region, region.Id, From: oldPlaces[key], To: newPlaces[key]));
            if (old.Kind != region.Kind)
                changes.Add(new DesignChange(DesignChangeOps.Changed, DesignTargets.Region, region.Id, DesignProperties.Kind,
                    old.Kind.ToString().ToLowerInvariant(), region.Kind.ToString().ToLowerInvariant()));
            Visibility(changes, DesignTargets.Region, region.Id, old.Hidden, region.Hidden);
            Span(changes, DesignTargets.Region, region.Id, old.Span, region.Span);
            Tokens(changes, DesignTargets.Region, region.Id, old.Tokens, region.Tokens);
        }

        var oldPlacements = before.AllPlacements.ToDictionary(p => p.Part, StringComparer.Ordinal);
        var newPlacements = after.AllPlacements.ToDictionary(p => p.Part, StringComparer.Ordinal);
        foreach (var placement in before.AllPlacements.Where(p => !newPlacements.ContainsKey(p.Part)))
            changes.Add(new DesignChange(DesignChangeOps.Removed, DesignTargets.Placement, placement.Part, From: oldPlaces[PartKey(placement.Part)]));
        foreach (var placement in after.AllPlacements)
        {
            var key = PartKey(placement.Part);
            if (!oldPlacements.TryGetValue(placement.Part, out var old))
            {
                changes.Add(new DesignChange(DesignChangeOps.Added, DesignTargets.Placement, placement.Part, After: placement.Display, To: newPlaces[key]));
                continue;
            }
            if (moved.Contains(key))
                changes.Add(new DesignChange(DesignChangeOps.Moved, DesignTargets.Placement, placement.Part, From: oldPlaces[key], To: newPlaces[key]));
            Visibility(changes, DesignTargets.Placement, placement.Part, old.Hidden, placement.Hidden);
            Span(changes, DesignTargets.Placement, placement.Part, old.Span, placement.Span);
            Tokens(changes, DesignTargets.Placement, placement.Part, old.Tokens, placement.Tokens);
            if (old.Display != placement.Display)
                changes.Add(new DesignChange(DesignChangeOps.Changed, DesignTargets.Placement, placement.Part, DesignProperties.Display, old.Display, placement.Display));
            if (old.BlockTemplateId != placement.BlockTemplateId)
                changes.Add(new DesignChange(DesignChangeOps.Changed, DesignTargets.Placement, placement.Part, DesignProperties.BlockTemplate,
                    old.BlockTemplateId?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    placement.BlockTemplateId?.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Nodes(changes, placement.Part, old, placement);
        }
        return changes;
    }

    private static void Nodes(List<DesignChange> changes, string part, Placement before, Placement after)
    {
        var old = before.AllNodes.ToDictionary(n => n.Node, StringComparer.Ordinal);
        var now = after.AllNodes.ToDictionary(n => n.Node, StringComparer.Ordinal);
        foreach (var node in before.AllNodes.Where(n => !now.ContainsKey(n.Node)))
            changes.Add(new DesignChange(DesignChangeOps.Removed, DesignTargets.Node, part, Node: node.Node,
                Tokens: TokenChanges(node.Tokens, null)));
        foreach (var node in after.AllNodes)
        {
            if (!old.TryGetValue(node.Node, out var was))
            {
                changes.Add(new DesignChange(node.Hidden ? DesignChangeOps.Hidden : DesignChangeOps.Added, DesignTargets.Node, part, Node: node.Node,
                    Tokens: TokenChanges(null, node.Tokens) is { Count: > 0 } added ? added : null));
                continue;
            }
            if (was.Hidden != node.Hidden)
                changes.Add(new DesignChange(node.Hidden ? DesignChangeOps.Hidden : DesignChangeOps.Shown, DesignTargets.Node, part, Node: node.Node));
            if (TokenChanges(was.Tokens, node.Tokens) is { Count: > 0 } tokens)
                changes.Add(new DesignChange(DesignChangeOps.Changed, DesignTargets.Node, part, DesignProperties.Tokens, Tokens: tokens, Node: node.Node));
        }
    }

    private static void Visibility(List<DesignChange> changes, string target, string id, bool before, bool after)
    {
        if (before != after) changes.Add(new DesignChange(after ? DesignChangeOps.Hidden : DesignChangeOps.Shown, target, id));
    }

    private static void Span(List<DesignChange> changes, string target, string id, string? before, string? after)
    {
        if (before != after) changes.Add(new DesignChange(DesignChangeOps.Changed, target, id, DesignProperties.Span, before, after));
    }

    private static void Tokens(List<DesignChange> changes, string target, string id, IReadOnlyDictionary<string, string>? before,
        IReadOnlyDictionary<string, string>? after)
    {
        if (TokenChanges(before, after) is { Count: > 0 } tokens)
            changes.Add(new DesignChange(DesignChangeOps.Changed, target, id, DesignProperties.Tokens, Tokens: tokens));
    }

    /// <summary>The tokens that differ, by name.</summary>
    public static IReadOnlyList<TokenChange> TokenChanges(IReadOnlyDictionary<string, string>? before, IReadOnlyDictionary<string, string>? after)
    {
        before ??= new Dictionary<string, string>();
        after ??= new Dictionary<string, string>();
        return [.. before.Keys.Union(after.Keys).Order(StringComparer.Ordinal)
            .Select(k => new TokenChange(k, before.TryGetValue(k, out var b) ? b : null, after.TryGetValue(k, out var a) ? a : null))
            .Where(t => t.Before != t.After)];
    }

    // ───────────── positions and moves ─────────────

    private static string RegionKey(string id) => "r:" + id;
    private static string PartKey(string part) => "p:" + part;

    /// <summary>Every region's and placement's position: its parent and its index among the parent's children (regions and placements share one order).</summary>
    private static Dictionary<string, DesignPosition> Places(ViewDesign view)
    {
        var children = view.AllRegions.Select((r, i) => (Key: RegionKey(r.Id), Parent: r.ParentId, r.Order, Seq: i))
            .Concat(view.AllPlacements.Select((p, i) => (Key: PartKey(p.Part), Parent: (string?)p.RegionId, p.Order, Seq: view.AllRegions.Count + i)));
        var places = new Dictionary<string, DesignPosition>(StringComparer.Ordinal);
        foreach (var group in children.GroupBy(c => c.Parent ?? ""))
        {
            var index = 0;
            foreach (var child in group.OrderBy(c => c.Order).ThenBy(c => c.Seq))
                places[child.Key] = new DesignPosition(child.Parent, index++);
        }
        return places;
    }

    /// <summary>
    /// The children that moved: to another parent, or out of the longest run that kept its order among the children
    /// that stayed under the same parent.
    /// </summary>
    private static HashSet<string> Moved(Dictionary<string, DesignPosition> before, Dictionary<string, DesignPosition> after)
    {
        var moved = new HashSet<string>(StringComparer.Ordinal);
        var stayed = new List<string>();
        foreach (var (key, place) in after)
        {
            if (!before.TryGetValue(key, out var was)) continue;
            if (was.Parent != place.Parent) moved.Add(key);
            else stayed.Add(key);
        }
        foreach (var group in stayed.GroupBy(k => after[k].Parent ?? ""))
        {
            var oldOrder = group.OrderBy(k => before[k].Index).ToList();
            var newOrder = group.OrderBy(k => after[k].Index).ToList();
            var kept = Lcs(oldOrder, newOrder);
            moved.UnionWith(group.Where(k => !kept.Contains(k)));
        }
        return moved;
    }

    /// <summary>The longest common subsequence of two orders of the same keys.</summary>
    private static HashSet<string> Lcs(List<string> a, List<string> b)
    {
        var table = new int[a.Count + 1, b.Count + 1];
        for (var i = a.Count - 1; i >= 0; i--)
            for (var j = b.Count - 1; j >= 0; j--)
                table[i, j] = a[i] == b[j] ? table[i + 1, j + 1] + 1 : Math.Max(table[i + 1, j], table[i, j + 1]);
        var kept = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0, j = 0; i < a.Count && j < b.Count;)
        {
            if (a[i] == b[j]) { kept.Add(a[i]); i++; j++; }
            else if (table[i + 1, j] >= table[i, j + 1]) i++;
            else j++;
        }
        return kept;
    }
}
