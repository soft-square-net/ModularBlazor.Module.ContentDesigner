namespace soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;

/// <summary>
/// One change of the base a re-sync offers (<see cref="ViewResync"/>). <see cref="Id"/> names it in the request that applies
/// it: <c>{target}:{id}[#{node}]/{aspect}</c>, the aspect being <c>presence</c> (added or removed), <c>position</c>
/// (moved), <c>hidden</c>, <c>node</c> (a node override) or the setting changed (<c>span</c>, <c>tokens</c>,
/// <c>display</c>, <c>blockTemplate</c>, <c>kind</c>). <see cref="Conflict"/>: the view changed the same thing since it
/// was copied, so applying it would undo the view's own change.
/// </summary>
public sealed record ResyncChange(string Id, DesignChange Change, bool Conflict);

/// <summary>
/// A 3-way comparison of an Own view with its base: the base when the view was copied (<see cref="BaseVersion"/>), the base
/// now (<see cref="CurrentVersion"/>) and the view. <see cref="Changes"/> are the base's changes since the copy, which a
/// re-sync can apply one by one; <see cref="ViewChanges"/> the view's own changes since, for context.
/// <see cref="AncestorFound"/> is false when no revision holds the base as it was at <see cref="BaseVersion"/> (a design
/// imported, or copied before revisions were kept): the changes are then every difference between the view and its base.
/// <see cref="UpToDate"/>: the base has not changed since the copy.
/// </summary>
public sealed record ViewResync(
    ViewKind View,
    ViewKind Base,
    string? BaseVersion,
    string CurrentVersion,
    bool AncestorFound,
    IReadOnlyList<ResyncChange> Changes,
    IReadOnlyList<DesignChange> ViewChanges)
{
    public bool UpToDate => BaseVersion == CurrentVersion;
}

/// <summary>
/// The view commands of the independent views plan (V1), pure: each takes the views and returns new, checked ones, so a
/// post design records each as one revision and the studio as one undo step.
/// <list type="bullet">
/// <item><see cref="Fork"/> («نسخ مستقل»): a view gets its own copy of what a view shows, and remembers that base and its version.</item>
/// <item><see cref="Link"/> («ربط»): a view drops its own copy and follows a base again.</item>
/// <item><see cref="Resync"/> («مزامنة»): an Own view takes the base's changes picked from a 3-way comparison (<see cref="Compare"/>).</item>
/// </list>
/// </summary>
public static class ViewOps
{
    public static class Aspects
    {
        public const string Presence = "presence";
        public const string Position = "position";
        public const string Hidden = "hidden";
        public const string Node = "node";
    }

    /// <summary>
    /// <paramref name="view"/> gets its own copy of what <paramref name="from"/> shows (by default, the view it is Linked
    /// to), with <c>base</c> = <paramref name="from"/> and <c>baseVersion</c> = its version now. An Own view may be copied
    /// again from a view named, which replaces its copy.
    /// </summary>
    public static DesignViews Fork(DesignViews views, ViewKind view, ViewKind? from = null)
    {
        views = views.Checked();
        var design = views[view];
        if (from is null)
        {
            from = design.LinkedTo
                ?? throw new DomainException(Texts.T("The {0} view has its own design already; name the view to copy it from.", view.Key()));
        }
        if (from == view) throw new DomainException(Texts.T("The {0} view cannot be copied from itself.", view.Key()));
        var source = views.Resolve(from.Value);
        var copy = new ViewDesign(source.Regions, source.Placements, Mode: ViewMode.Own, Base: from, BaseVersion: ViewsMigration.VersionOf(source));
        return views.With(view, copy).Checked();
    }

    /// <summary>
    /// <paramref name="view"/> drops its own copy and follows <paramref name="base"/>. The views Linked to it keep following
    /// it, so they show the base too. Refused when the base already follows the view (a loop).
    /// </summary>
    public static DesignViews Link(DesignViews views, ViewKind view, ViewKind @base)
    {
        views = views.Checked();
        if (@base == view) throw new DomainException(Texts.T("The {0} view cannot be linked to itself.", view.Key()));
        if (views.Reach(view).Contains(@base))
            throw new DomainException(Texts.T("The {0} view follows the {1} view: linking them would loop.", @base.Key(), view.Key()));
        if (views[view].LinkedTo == @base) return views;
        return views.With(view, ViewDesign.Linked(@base)).Checked();
    }

    /// <summary>
    /// The 3-way comparison of an Own view with its base. <paramref name="ancestor"/> is the base as it was at the view's
    /// <c>baseVersion</c> (from the design's revisions), or null when none was found.
    /// </summary>
    public static ViewResync Compare(DesignViews views, ViewKind view, ViewDesign? ancestor)
    {
        views = views.Checked();
        var design = views[view];
        if (design.Mode != ViewMode.Own || design.Base is not { } @base)
            throw new DomainException(Texts.T("The {0} view has no base to re-sync with: it is linked, or it is the view the others start from.", view.Key()));
        var current = views.Resolve(@base);
        var from = ancestor ?? design;
        var mine = DesignDiffer.Compare(from, design);
        var mineKeys = mine.Select(Key).ToHashSet(StringComparer.Ordinal);
        var changes = DesignDiffer.Compare(from, current)
            .GroupBy(Key, StringComparer.Ordinal) // a node added with its tokens and hidden is one change
            .Select(g => new ResyncChange(g.Key, g.First(), mineKeys.Contains(g.Key) && !ReferenceEquals(Apply(design, current, g.First()), design)
                && ViewsMigration.VersionOf(Apply(design, current, g.First())) != ViewsMigration.VersionOf(design)))
            .ToList();
        return new ViewResync(view, @base, design.BaseVersion, ViewsMigration.VersionOf(current), ancestor is not null, changes, mine);
    }

    /// <summary>
    /// Applies the base's changes named by <paramref name="changeIds"/> (null: every one that is not a
    /// <see cref="ResyncChange.Conflict"/>) to the Own view, which then remembers the base's version now: changes left out
    /// are declined, and are not offered again until the base changes them anew.
    /// </summary>
    public static DesignViews Resync(DesignViews views, ViewKind view, ViewDesign? ancestor, IReadOnlyCollection<string>? changeIds)
    {
        var compare = Compare(views, view, ancestor);
        views = views.Checked();
        var byId = compare.Changes.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var unknown = changeIds?.Where(id => !byId.ContainsKey(id)).ToList() ?? [];
        if (unknown.Count > 0)
            throw new DomainException(Texts.T("The base has no change '{0}' to re-sync; compare again.", unknown[0]));
        var picked = changeIds is null ? compare.Changes.Where(c => !c.Conflict) : changeIds.Distinct(StringComparer.Ordinal).Select(id => byId[id]);

        var design = views[view];
        var current = views.Resolve(compare.Base);
        foreach (var change in picked) design = Apply(design, current, change.Change);
        return views.With(view, design with { BaseVersion = compare.CurrentVersion }).Checked();
    }

    /// <summary>The id of a change: what it is about and which of its aspects.</summary>
    public static string Key(DesignChange change)
    {
        var aspect = change.Target == DesignTargets.Node ? Aspects.Node : change.Op switch
        {
            DesignChangeOps.Added or DesignChangeOps.Removed => Aspects.Presence,
            DesignChangeOps.Moved => Aspects.Position,
            DesignChangeOps.Hidden or DesignChangeOps.Shown => Aspects.Hidden,
            _ => change.Property ?? change.Op
        };
        return $"{change.Target}:{change.Id}{(change.Node is null ? "" : "#" + change.Node)}/{aspect}";
    }

    /// <summary>The view with one aspect of a region or a placement as the base has it now.</summary>
    private static ViewDesign Apply(ViewDesign view, ViewDesign @base, DesignChange change)
    {
        var aspect = Key(change)[(Key(change).LastIndexOf('/') + 1)..];
        switch (change.Target)
        {
            case DesignTargets.Region:
            {
                var theirs = @base.AllRegions.FirstOrDefault(r => r.Id == change.Id);
                var mine = view.AllRegions.FirstOrDefault(r => r.Id == change.Id);
                if (aspect == Aspects.Presence)
                {
                    if (theirs is null) return mine is null ? view : view with { Regions = [.. view.AllRegions.Where(r => r.Id != change.Id)] };
                    return mine is not null ? view : view with { Regions = [.. view.AllRegions, theirs] };
                }
                if (theirs is null || mine is null) return view;
                var changed = aspect switch
                {
                    Aspects.Position => mine with { ParentId = theirs.ParentId, Order = theirs.Order },
                    Aspects.Hidden => mine with { Hidden = theirs.Hidden },
                    DesignProperties.Kind => mine with { Kind = theirs.Kind },
                    DesignProperties.Span => mine with { Span = theirs.Span },
                    DesignProperties.Tokens => mine with { Tokens = theirs.Tokens },
                    _ => mine
                };
                return changed == mine ? view : view with { Regions = [.. view.AllRegions.Select(r => r.Id == change.Id ? changed : r)] };
            }
            case DesignTargets.Placement or DesignTargets.Node:
            {
                var theirs = @base.AllPlacements.FirstOrDefault(p => p.Part == change.Id);
                var mine = view.AllPlacements.FirstOrDefault(p => p.Part == change.Id);
                if (aspect == Aspects.Presence)
                {
                    if (theirs is null) return mine is null ? view : view with { Placements = [.. view.AllPlacements.Where(p => p.Part != change.Id)] };
                    return mine is not null ? view : view with { Placements = [.. view.AllPlacements, theirs] };
                }
                if (mine is null) return view;
                Placement changed;
                if (aspect == Aspects.Node)
                {
                    var node = theirs?.NodeOf(change.Node!);
                    var nodes = mine.AllNodes.Where(n => n.Node != change.Node).ToList();
                    if (node is not null) nodes.Add(node);
                    changed = mine with { Nodes = nodes.Count == 0 ? null : nodes };
                }
                else
                {
                    if (theirs is null) return view;
                    changed = aspect switch
                    {
                        Aspects.Position => mine with { RegionId = theirs.RegionId, Order = theirs.Order },
                        Aspects.Hidden => mine with { Hidden = theirs.Hidden },
                        DesignProperties.Span => mine with { Span = theirs.Span },
                        DesignProperties.Tokens => mine with { Tokens = theirs.Tokens },
                        DesignProperties.Display => mine with { Display = theirs.Display },
                        DesignProperties.BlockTemplate => mine with { BlockTemplateId = theirs.BlockTemplateId },
                        _ => mine
                    };
                }
                return changed == mine ? view : view with { Placements = [.. view.AllPlacements.Select(p => p.Part == change.Id ? changed : p)] };
            }
            default:
                return view;
        }
    }
}
