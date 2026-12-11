namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>How a part stands in one view: shown, placed but hidden, not placed at all.</summary>
public enum PartState { Shown, Hidden, Absent }

/// <summary>One cell of the structure × views matrix.</summary>
/// <param name="State">The part in this view (as the view resolves it: a Linked view shows its source's).</param>
/// <param name="Own">The part has settings of its own there (style tokens, a display, a block template, a span, node overrides).</param>
public sealed record MatrixCell(PartState State, bool Own);

public sealed record MatrixRow(string Part, string Title, IReadOnlyDictionary<string, MatrixCell> Cells)
{
    /// <summary>The part is not the same in every view: not shown in some, or with own settings in some.</summary>
    public bool Differs => Cells.Values.Select(c => c.State).Distinct().Count() > 1 || Cells.Values.Any(c => c.Own);
}

/// <summary>What the All views board says about one view: its mode, base and whether the base changed since the copy.</summary>
public sealed record ViewBadge(string View, bool Linked, string? Base, bool OutOfDate, int Shown, int Hidden);

/// <summary>
/// The structure × views matrix of the All views board (new studio layout plan, S5): one row for every part the design
/// places in any offered view, one column per view, read from the design as it is being edited (no server call). A Linked view shows
/// what its source shows, so its cells equal the source's; ● is shown, ○ placed but hidden (not shown), — not placed, ◆ the
/// part has settings of its own there.
/// </summary>
public static class AllViewsMatrix
{
    public static IReadOnlyList<MatrixRow> Build(DViews views, IReadOnlyList<string> offered, Func<string, string> title)
    {
        var parts = new List<string>();
        foreach (var view in offered)
            foreach (var placement in DesignEditor.Resolve(views, view).AllPlacements.OrderBy(p => p.Order))
                if (!parts.Contains(placement.Part)) parts.Add(placement.Part);

        return [.. parts.Select(part => new MatrixRow(part, title(part), offered.ToDictionary(view => view, view => CellOf(DesignEditor.Resolve(views, view), part), StringComparer.Ordinal)))];
    }

    public static MatrixCell CellOf(DView resolved, string part)
    {
        if (DesignEditor.FindPlacement(resolved, part) is not { } placement) return new(PartState.Absent, false);
        var region = DesignEditor.FindRegion(resolved, placement.RegionId);
        var hidden = placement.Hidden || region?.Hidden == true;
        var own = placement.Span is not null || placement.HasOverrides || placement.BlockTemplateId is not null || placement.Display is not null;
        return new(hidden ? PartState.Hidden : PartState.Shown, own);
    }

    public static IReadOnlyList<ViewBadge> Badges(DViews views, IReadOnlyList<string> offered, IReadOnlySet<string> outOfDate) =>
        [.. offered.Select(view =>
        {
            var design = views[view];
            var resolved = DesignEditor.Resolve(views, view);
            var linked = design.LinkedTo is not null;
            return new ViewBadge(view, linked, design.LinkedTo ?? design.Base, !linked && outOfDate.Contains(view),
                resolved.AllPlacements.Count(p => CellOf(resolved, p.Part).State == PartState.Shown),
                resolved.AllPlacements.Count(p => CellOf(resolved, p.Part).State == PartState.Hidden));
        })];
}
