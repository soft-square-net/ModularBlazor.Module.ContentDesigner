namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>An edit the design rules do not allow; the message says why.</summary>
public class EditException(string message) : Exception(message);

/// <summary>An edit the caller's rights do not allow (a block whose template asks for a permission they lack): refused as forbidden, not as invalid.</summary>
public sealed class EditForbiddenException(string message) : EditException(message);

/// <summary>
/// The studio's edits, pure: each takes the views and returns new ones. One rule (the independent views plan, V1): an
/// edit changes the view it is made in and every view Linked to it, and nothing else. A view Linked to another is copied
/// first (copy on write, <see cref="Detach"/>: it becomes Own, based on the view it followed), so the views it followed
/// stay as they were; structure (regions, and which region a part is in) is no longer shared by the web views.
/// Selection ids: a region is <c>region:{id}</c>, a part its own text (<c>prop:headline</c>, <c>content:{id}</c>, <c>body</c>).
/// </summary>
public static partial class DesignEditor
{
    public const string RegionPrefix = "region:";
    public const string BlockPrefix = "block:";

    /// <summary>The body part: the post's body tree and its contents no placement names (Displays D2; formerly <c>items</c>).</summary>
    public const string Body = "body";

    /// <summary>The body part's name in designs saved before Displays D2; read as <see cref="Body"/>.</summary>
    public const string LegacyItems = "items";

    public const int MaxDepth = 4;
    public const int MaxOrder = 24;

    public static bool IsRegion(string id) => id.StartsWith(RegionPrefix, StringComparison.Ordinal);

    public static string RegionId(string id) => id[RegionPrefix.Length..];

    // ───────────── inheritance ─────────────

    /// <summary>The view whose own design <paramref name="view"/> shows (itself, or the end of its inheritance).</summary>
    public static string SourceOf(DViews views, string view)
    {
        var seen = new HashSet<string>();
        var current = view;
        while (views[current].LinkedTo is { } from)
        {
            if (!seen.Add(current)) throw new EditException(L["The {0} view inherits in a loop.", Views.Label(view)]);
            current = from;
        }
        return current;
    }

    public static DView Resolve(DViews views, string view) => views[SourceOf(views, view)];

    /// <summary>
    /// Fork («نسخ مستقل»): a Linked view gets its own copy of what it showed, based on the view it followed. Its base version
    /// is the server's to fill in when the draft is saved (the base's version then).
    /// </summary>
    public static DViews Detach(DViews views, string view)
    {
        var own = views[view];
        if (own.LinkedTo is not { } from) return views;
        var shown = Resolve(views, view);
        return views.With(view, new DView(shown.Regions, shown.Placements, Mode: DView.Own, Base: from));
    }

    /// <summary>
    /// Link («ربط»): the view drops its own copy and follows <paramref name="from"/>. The views Linked to it follow along
    /// (an edit reaches the view and every view Linked to it).
    /// </summary>
    public static DViews Inherit(DViews views, string view, string from)
    {
        if (view == from) throw new EditException(L["The {0} view cannot inherit from itself.", Views.Label(view)]);
        for (var current = from; views[current].LinkedTo is { } next; current = next)
            if (next == view) throw new EditException(L["{0} already shows {1}: that would be a loop.", Views.Label(from), Views.Label(view)]);
        return views.With(view, DView.Inherit(from));
    }

    /// <summary>The views an edit of <paramref name="view"/> reaches: the view and every view Linked to it (directly or not).</summary>
    public static IReadOnlyList<string> Reach(DViews views, string view) =>
        [.. Views.All.Where(v => v == view || Follows(views, v, view))];

    private static bool Follows(DViews views, string view, string target)
    {
        var seen = new HashSet<string>();
        for (var current = view; views[current].LinkedTo is { } next && seen.Add(current); current = next)
            if (next == target) return true;
        return false;
    }

    /// <summary>
    /// «كل العروض» in Properties (studio design v1): the change is made in every view that has its own design and has the part;
    /// a Linked view follows its base, so none is forked.
    /// </summary>
    public static DViews InEveryView(DViews views, string id, Func<DViews, string, DViews> change)
    {
        var next = views;
        foreach (var view in Views.All)
            if (next[view].LinkedTo is null && Exists(next[view], id)) next = change(next, view);
        return next;
    }

    // ───────────── reading ─────────────

    public static DRegion? FindRegion(DView view, string regionId) => view.AllRegions.FirstOrDefault(r => r.Id == regionId);

    public static DPlacement? FindPlacement(DView view, string part) => view.AllPlacements.FirstOrDefault(p => p.Part == part);

    /// <summary>Whether a selection id names something in the view.</summary>
    public static bool Exists(DView view, string id) =>
        IsRegion(id) ? FindRegion(view, RegionId(id)) is not null : FindPlacement(view, id) is not null;

    /// <summary>The region a selection is in (a region's parent; null at the top).</summary>
    public static string? ParentOf(DView view, string id) =>
        IsRegion(id) ? FindRegion(view, RegionId(id))?.ParentId : FindPlacement(view, id)?.RegionId;

    /// <summary>A region's children in display order: regions and placements share one order.</summary>
    public static IReadOnlyList<string> Children(DView view, string? regionId)
    {
        var regions = view.AllRegions.Select((r, i) => (Id: RegionPrefix + r.Id, r.Order, Type: 0, Index: i, Parent: r.ParentId));
        var parts = view.AllPlacements.Select((p, i) => (Id: p.Part, p.Order, Type: 1, Index: i, Parent: (string?)p.RegionId));
        return [.. regions.Concat(parts).Where(c => c.Parent == regionId).OrderBy(c => c.Order).ThenBy(c => c.Type).ThenBy(c => c.Index).Select(c => c.Id)];
    }

    public static int Depth(DView view, string regionId)
    {
        var depth = 0;
        for (var region = FindRegion(view, regionId); region is not null; region = region.ParentId is null ? null : FindRegion(view, region.ParentId))
            if (++depth > 16) break;
        return depth;
    }

    // ───────────── per view ─────────────

    /// <summary>Changes a placement in one view.</summary>
    public static DViews SetPlacement(DViews views, string view, string part, Func<DPlacement, DPlacement> change)
    {
        var detached = Detach(views, view);
        var design = detached[view];
        var placement = FindPlacement(design, part) ?? throw new EditException(L["'{0}' is not placed in the {1} view.", part, Views.Label(view)]);
        var changed = Checked(change(placement));
        return detached.With(view, design with { Placements = [.. design.AllPlacements.Select(p => p.Part == part ? changed : p)] });
    }

    /// <summary>Changes a region in one view.</summary>
    public static DViews SetRegion(DViews views, string view, string regionId, Func<DRegion, DRegion> change)
    {
        var detached = Detach(views, view);
        var design = detached[view];
        var region = FindRegion(design, regionId) ?? throw new EditException(L["The {0} view has no region '{1}'.", Views.Label(view), regionId]);
        var changed = Checked(change(region));
        return detached.With(view, design with { Regions = [.. design.AllRegions.Select(r => r.Id == regionId ? changed : r)] });
    }

    /// <summary>Sets (or with null removes) a style token on a region or a placement, in one view.</summary>
    public static DViews SetToken(DViews views, string view, string id, string token, string? value)
    {
        if (value is not null && !Tokens.IsKnown(token, value)) throw new EditException(L["'{0}' is not a value of the token '{1}'.", value, token]);
        IReadOnlyDictionary<string, string> With(IReadOnlyDictionary<string, string>? tokens)
        {
            var result = new Dictionary<string, string>(tokens ?? new Dictionary<string, string>(), StringComparer.Ordinal);
            if (value is null) result.Remove(token); else result[token] = value;
            return result;
        }
        return IsRegion(id)
            ? SetRegion(views, view, RegionId(id), r => r with { Tokens = With(r.Tokens) })
            : SetPlacement(views, view, id, p => p with { Tokens = With(p.Tokens) });
    }

    public static DViews SetHidden(DViews views, string view, string id, bool hidden) =>
        IsRegion(id) ? SetRegion(views, view, RegionId(id), r => r with { Hidden = hidden }) : SetPlacement(views, view, id, p => p with { Hidden = hidden });

    public static DViews SetSpan(DViews views, string view, string id, string? span) =>
        IsRegion(id) ? SetRegion(views, view, RegionId(id), r => r with { Span = span }) : SetPlacement(views, view, id, p => p with { Span = span });

    /// <summary>Moves a region or a part one place earlier (<paramref name="by"/> -1) or later (1) among its siblings, in one view.</summary>
    public static DViews Move(DViews views, string view, string id, int by)
    {
        var detached = Detach(views, view);
        var design = detached[view];
        if (!Exists(design, id)) throw new EditException(L["The {0} view has no '{1}'.", Views.Label(view), id]);
        var siblings = Children(design, ParentOf(design, id)).ToList();
        var at = siblings.IndexOf(id);
        var to = Math.Clamp(at + by, 0, siblings.Count - 1);
        if (to == at) return views;
        siblings.RemoveAt(at);
        siblings.Insert(to, id);
        return detached.With(view, Renumber(design, siblings));
    }

    /// <summary>Copies a region's or a part's settings (order, hidden, span, tokens, node overrides) from one view to another.</summary>
    public static DViews CopyTo(DViews views, string from, string to, string id)
    {
        if (from == to) return views;
        var source = Resolve(views, from);
        var detached = Detach(views, to);
        var target = detached[to];
        if (!Exists(source, id)) throw new EditException(L["The {0} view has no '{1}'.", Views.Label(from), id]);
        if (!Exists(target, id)) throw new EditException(L["The {0} view has no '{1}' to copy to.", Views.Label(to), id]);
        if (IsRegion(id))
        {
            var r = FindRegion(source, RegionId(id))!;
            return SetRegion(detached, to, r.Id, x => x with { Order = r.Order, Hidden = r.Hidden, Span = r.Span, Tokens = r.Tokens });
        }
        var p = FindPlacement(source, id)!;
        return SetPlacement(detached, to, id, x => x with { Order = p.Order, Hidden = p.Hidden, Span = p.Span, Tokens = p.Tokens, Nodes = p.Nodes });
    }

    // ───────────── structure ─────────────

    /// <summary>
    /// The views a structural edit in <paramref name="view"/> changes: the view alone (copied first when it is Linked).
    /// The views Linked to it follow it; no other view changes (the old rule that structure reaches every web view with a
    /// design of its own is gone: views schema 2).
    /// </summary>
    public static (DViews Views, IReadOnlyList<string> Targets) StructureTargets(DViews views, string view) =>
        (Detach(views, view), [view]);

    /// <summary>Adds a region (in <paramref name="parentId"/>, or at the top) at the end; returns its id.</summary>
    public static (DViews Views, string RegionId) AddRegion(DViews views, string view, string kind, string? parentId)
    {
        if (kind is not ("Section" or "Row" or "Column")) throw new EditException(L["'{0}' is not a region kind (Section, Row, Column).", kind]);
        var (result, targets) = StructureTargets(views, view);
        if (parentId is not null)
        {
            if (FindRegion(result[view], parentId) is null) throw new EditException(L["There is no region '{0}'.", parentId]);
            if (Depth(result[view], parentId) + 1 > MaxDepth) throw new EditException(L["Regions nest at most {0} deep.", MaxDepth]);
        }
        var taken = Views.All.SelectMany(v => result[v].AllRegions).Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var stem = kind.ToLowerInvariant();
        var id = Enumerable.Range(1, 1000).Select(n => $"{stem}-{n}").First(candidate => !taken.Contains(candidate));
        foreach (var target in targets)
        {
            var design = result[target];
            var order = NextOrder(design, parentId);
            result = result.With(target, design with { Regions = [.. design.AllRegions, new DRegion(id, kind, parentId, order)] });
        }
        return (result, id);
    }

    /// <summary>Removes an empty region (no regions or parts in it in any view it is in).</summary>
    public static DViews RemoveRegion(DViews views, string view, string regionId)
    {
        var (result, targets) = StructureTargets(views, view);
        foreach (var target in targets)
        {
            var design = result[target];
            if (FindRegion(design, regionId) is null) continue;
            if (Children(design, regionId).Count > 0)
                throw new EditException(L["Region '{0}' is not empty in the {1} view: move or remove what is in it first.", regionId, Views.Label(target)]);
            result = result.With(target, design with { Regions = [.. design.AllRegions.Where(r => r.Id != regionId)] });
        }
        return result;
    }

    /// <summary>
    /// Inserts a new block (<c>block:{template}-{n}</c>) into a region at a position, in this view and the views Linked
    /// to it, as <see cref="Place"/> does; returns its id.
    /// </summary>
    public static (DViews Views, string PartId) InsertBlock(DViews views, string view, DBlock block, string regionId, int index)
    {
        var (result, targets) = StructureTargets(views, view);
        if (FindRegion(result[view], regionId) is null) throw new EditException(L["The {0} view has no region '{1}'.", Views.Label(view), regionId]);
        var taken = Views.All.SelectMany(v => result[v].AllPlacements).Select(p => p.Part).ToHashSet(StringComparer.Ordinal);
        var part = Enumerable.Range(1, 10000).Select(n => $"{BlockPrefix}{block.Template}-{n}").First(candidate => !taken.Contains(candidate));
        foreach (var target in targets)
        {
            var design = result[target];
            if (FindRegion(design, regionId) is null) throw new EditException(L["The {0} view has no region '{1}'.", Views.Label(target), regionId]);
            var placement = new DPlacement(part, regionId, NextOrder(design, regionId), Block: block);
            result = result.With(target, design with { Placements = [.. design.AllPlacements, placement] });
        }
        return (Order(result, view, part, regionId, index), part);
    }

    /// <summary>Places a part in a region (at the end), or moves it there when it is placed already.</summary>
    public static DViews Place(DViews views, string view, string part, string regionId)
    {
        if (!IsPart(part)) throw new EditException(L["'{0}' is not a part (a post value, a content or the body).", part]);
        var (result, targets) = StructureTargets(views, view);
        foreach (var target in targets)
        {
            var design = result[target];
            if (FindRegion(design, regionId) is null) throw new EditException(L["The {0} view has no region '{1}'.", Views.Label(target), regionId]);
            var existing = FindPlacement(design, part);
            if (existing?.RegionId == regionId) continue;
            var order = NextOrder(design, regionId);
            var placement = existing is null ? new DPlacement(part, regionId, order) : existing with { RegionId = regionId, Order = order };
            result = result.With(target, design with
            {
                Placements = [.. design.AllPlacements.Where(p => p.Part != part), placement]
            });
        }
        return result;
    }

    /// <summary>Takes a part out of the views (a content then shows through the <c>body</c>, if that is placed).</summary>
    public static DViews Unplace(DViews views, string view, string part)
    {
        var (result, targets) = StructureTargets(views, view);
        foreach (var target in targets)
        {
            var design = result[target];
            result = result.With(target, design with { Placements = [.. design.AllPlacements.Where(p => p.Part != part)] });
        }
        return result;
    }

    /// <summary>
    /// What Delete does in a view: an empty region is removed (from every view that shares the structure); anything else
    /// is hidden in this view only (<see cref="Hide"/>), so the post keeps it and the other views still show it.
    /// </summary>
    public static DViews Delete(DViews views, string view, string id)
    {
        if (IsRegion(id))
        {
            var (_, targets) = StructureTargets(views, view);
            var regionId = RegionId(id);
            var empty = targets.All(t => Resolve(views, t) is var d && (FindRegion(d, regionId) is null || Children(d, regionId).Count == 0));
            return empty ? RemoveRegion(views, view, regionId) : SetHidden(views, view, id, true);
        }
        return Hide(views, view, id);
    }

    /// <summary>
    /// Hides a part in one view. A content that shows through the <c>body</c> (it has no place of its own) first gets one where
    /// the <c>body</c> is, in every view that shares the structure, so that only this view stops showing it.
    /// </summary>
    public static DViews Hide(DViews views, string view, string part)
    {
        var shown = Resolve(views, view);
        if (FindPlacement(shown, part) is not null) return SetHidden(views, view, part, true);
        if (!IsContent(part) || FindPlacement(shown, Body) is not { } items)
            throw new EditException(L["'{0}' is not on the page in the {1} view.", part, Views.Label(view)]);

        var result = Place(views, view, part, items.RegionId);
        var (_, targets) = StructureTargets(views, view);
        foreach (var target in targets)
        {
            var design = result[target];
            if (FindPlacement(design, Body) is not { } there || FindPlacement(design, part) is null) continue;
            var siblings = Children(design, there.RegionId).Where(x => x != part).ToList();
            result = Order(result, target, part, there.RegionId, siblings.IndexOf(Body));
        }
        return SetHidden(result, view, part, true);
    }

    /// <summary>Takes a part out of all four views (a content removed from the post).</summary>
    public static DViews Forget(DViews views, string part)
    {
        var result = views;
        foreach (var view in Views.All)
        {
            var design = result[view];
            if (design.AllPlacements.Any(p => p.Part == part))
                result = result.With(view, design with { Placements = [.. design.AllPlacements.Where(p => p.Part != part)] });
        }
        return result;
    }

    public static bool IsPart(string text) =>
        text == Body || (text.StartsWith("prop:", StringComparison.Ordinal) && text.Length > 5) || (text.StartsWith("content:", StringComparison.Ordinal) && text.Length > 8)
        || IsBlock(text);

    /// <summary>A block the design holds itself (<c>block:{id}</c>): a template and its data, not a value of the post.</summary>
    public static bool IsBlock(string text) => text.StartsWith(BlockPrefix, StringComparison.Ordinal) && text.Length > BlockPrefix.Length;

    public static bool IsContent(string text) => text.StartsWith("content:", StringComparison.Ordinal) && text.Length > 8;

    // ───────────── drag and drop ─────────────

    /// <summary>
    /// Moves a region or a part to position <paramref name="index"/> among the children of <paramref name="parentId"/>
    /// (null: the top, for regions only), in this view and the views Linked to it (as <see cref="Place"/>).
    /// </summary>
    public static DViews MoveTo(DViews views, string view, string id, string? parentId, int index)
    {
        var shown = Resolve(views, view);
        if (!Exists(shown, id)) throw new EditException(L["The {0} view has no '{1}'.", Views.Label(view), id]);
        if (!IsRegion(id) && parentId is null) throw new EditException(L["A part goes in a region."]);
        if (parentId is not null && FindRegion(shown, parentId) is null) throw new EditException(L["The {0} view has no region '{1}'.", Views.Label(view), parentId]);
        if (IsRegion(id)) CheckReparent(shown, RegionId(id), parentId);

        if (ParentOf(shown, id) == parentId) return Order(Detach(views, view), view, id, parentId, index);

        var (result, targets) = StructureTargets(views, view);
        foreach (var target in targets)
        {
            var design = result[target];
            if (!Exists(design, id)) continue;
            if (parentId is not null && FindRegion(design, parentId) is null)
                throw new EditException(L["The {0} view has no region '{1}'.", Views.Label(target), parentId]);
            var order = NextOrder(design, parentId);
            if (IsRegion(id))
            {
                var regionId = RegionId(id);
                CheckReparent(design, regionId, parentId);
                design = design with { Regions = [.. design.AllRegions.Select(r => r.Id == regionId ? r with { ParentId = parentId, Order = order } : r)] };
            }
            else
            {
                design = design with { Placements = [.. design.AllPlacements.Select(p => p.Part == id ? p with { RegionId = parentId!, Order = order } : p)] };
            }
            result = result.With(target, design);
        }
        return Order(result, view, id, parentId, index);
    }

    /// <summary>Places a part in a region at a position (moving it there when it is placed already).</summary>
    public static DViews PlaceAt(DViews views, string view, string part, string regionId, int index) =>
        Order(Place(views, view, part, regionId), view, part, regionId, index);

    /// <summary>Adds a region at a position (in <paramref name="parentId"/>, or at the top); returns its id.</summary>
    public static (DViews Views, string RegionId) AddRegionAt(DViews views, string view, string kind, string? parentId, int index)
    {
        var (result, id) = AddRegion(views, view, kind, parentId);
        return (Order(result, view, RegionPrefix + id, parentId, index), id);
    }

    /// <summary>
    /// The DynamicFields display a content shows through in one view (null: its field's <c>default</c>). A display is not
    /// checked here: a key the field has no display for shows the field's default (or the block renderer) on the canvas.
    /// </summary>
    public static DViews SetDisplay(DViews views, string view, string part, string? display)
    {
        if (!IsContent(part)) throw new EditException(L["Only a content shows through a display."]);
        if (display is not null && !BlockDisplayChoice.IsKey(display))
            throw new EditException(L["'{0}' is not a display key (lowercase words joined by '-', such as card).", display]);
        return SetPlacement(views, view, part, p => p with { Display = display });
    }

    /// <summary>A content's block template in one view (null: none).</summary>
    public static DViews SetBlockTemplate(DViews views, string view, string part, int? templateId)
    {
        if (!IsContent(part)) throw new EditException(L["Only a content takes a block template."]);
        return SetPlacement(views, view, part, p => p with { BlockTemplateId = templateId });
    }

    /// <summary>Stops using the block template, keeping its look: its tokens are copied under the placement's own.</summary>
    public static DViews DetachBlockTemplate(DViews views, string view, string part, IReadOnlyDictionary<string, string>? templateTokens) =>
        SetPlacement(views, view, part, p =>
        {
            var tokens = new Dictionary<string, string>(templateTokens ?? new Dictionary<string, string>(), StringComparer.Ordinal);
            foreach (var (token, value) in p.Tokens ?? new Dictionary<string, string>()) tokens[token] = value;
            return p with { BlockTemplateId = null, Tokens = tokens.Count == 0 ? null : tokens };
        });

    /// <summary>A region cannot go into itself or a region inside it, nor nest deeper than <see cref="MaxDepth"/>.</summary>
    private static void CheckReparent(DView design, string regionId, string? parentId)
    {
        for (var at = parentId; at is not null; at = FindRegion(design, at)?.ParentId)
            if (at == regionId) throw new EditException(L["Region '{0}' cannot go inside itself.", regionId]);
        var depth = (parentId is null ? 0 : Depth(design, parentId)) + Height(design, regionId, 0);
        if (depth > MaxDepth) throw new EditException(L["Regions nest at most {0} deep.", MaxDepth]);
    }

    /// <summary>The levels of a region and the regions inside it (1: no regions inside).</summary>
    private static int Height(DView design, string regionId, int guard) =>
        guard > 16 ? 1 : 1 + design.AllRegions.Where(r => r.ParentId == regionId).Select(r => Height(design, r.Id, guard + 1)).DefaultIfEmpty(0).Max();

    /// <summary>Puts <paramref name="id"/> at <paramref name="index"/> among its siblings in one view (the others keep their order).</summary>
    private static DViews Order(DViews views, string view, string id, string? parentId, int index)
    {
        var design = views[view];
        var siblings = Children(design, parentId).Where(x => x != id).ToList();
        siblings.Insert(Math.Clamp(index, 0, siblings.Count), id);
        return views.With(view, Renumber(design, siblings));
    }

    // ───────────── helpers ─────────────

    private static int NextOrder(DView design, string? regionId)
    {
        var orders = design.AllRegions.Where(r => r.ParentId == regionId).Select(r => r.Order)
            .Concat(regionId is null ? [] : design.AllPlacements.Where(p => p.RegionId == regionId).Select(p => p.Order)).ToList();
        return Math.Min(orders.Count == 0 ? 0 : orders.Max() + 1, MaxOrder);
    }

    /// <summary>Gives the siblings the orders 0, 1, 2, ... in the list's order.</summary>
    private static DView Renumber(DView design, IReadOnlyList<string> siblings)
    {
        var rank = siblings.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => Math.Min(x.i, MaxOrder), StringComparer.Ordinal);
        return design with
        {
            Regions = [.. design.AllRegions.Select(r => rank.TryGetValue(RegionPrefix + r.Id, out var o) ? r with { Order = o } : r)],
            Placements = [.. design.AllPlacements.Select(p => rank.TryGetValue(p.Part, out var o) ? p with { Order = o } : p)]
        };
    }

    private static DPlacement Checked(DPlacement p)
    {
        if (!Tokens.IsSpan(p.Span)) throw new EditException(L["A span is 1 to 12 columns or full width."]);
        return p;
    }

    private static DRegion Checked(DRegion r)
    {
        if (!Tokens.IsSpan(r.Span)) throw new EditException(L["A span is 1 to 12 columns or full width."]);
        return r;
    }
}
