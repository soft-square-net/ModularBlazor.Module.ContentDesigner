using soft.square.net.WebApi.Modules.ContentDesigner.Core;
namespace soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;

/// <summary>
/// The four views of a design (a post's, or a document template's). A view is Linked to a base view (it follows it live)
/// or has its Own copy (<see cref="ViewMode"/>); links never loop. One content tree, four designs: views reorder, hide,
/// span and restyle the same parts.
/// </summary>
public sealed record DesignViews(ViewDesign Mobile, ViewDesign Tablet, ViewDesign Desktop, ViewDesign Amp)
{
    /// <summary>The schema of the views this version writes: 2, every view with its <see cref="ViewDesign.Mode"/>.</summary>
    public const int CurrentSchema = 2;

    /// <summary>
    /// The schema the views were written in: 2 (<see cref="CurrentSchema"/>, Linked and Own views), or 0 for views from
    /// before schema versions (schema 1, <see cref="ViewDesign.InheritsFrom"/>). <see cref="ViewsMigration.Migrate"/>
    /// brings them to 2.
    /// </summary>
    public int Schema { get; init; }

    /// <summary>
    /// The format the post is shown in (<see cref="PostFormats"/>: a page display of its kind, <c>full</c> or
    /// <c>full-…</c>), or null: the post shows its own arrangement (the four views). The studio's Formats panel sets it
    /// (one undo step); a published design that names one is rendered through that display. The views are kept, so
    /// clearing it brings the arrangement back.
    /// </summary>
    public string? Format { get; init; }

    /// <summary>The starter section on Mobile, the base; Tablet, Desktop and AMP are Linked to it (decision 1, 2026-12-11).</summary>
    public static DesignViews Starter { get; } = new(
        ViewDesign.Starter with { Mode = ViewMode.Own },
        ViewDesign.Linked(ViewKind.Mobile),
        ViewDesign.Linked(ViewKind.Mobile),
        ViewDesign.Linked(ViewKind.Mobile)) { Schema = CurrentSchema };

    /// <summary><see cref="ViewDesign.StarterFor"/> on Mobile, the base; Tablet, Desktop and AMP are Linked to it.</summary>
    public static DesignViews StarterFor(IReadOnlyList<KindValue> values) => new(
        ViewDesign.StarterFor(values) with { Mode = ViewMode.Own },
        ViewDesign.Linked(ViewKind.Mobile),
        ViewDesign.Linked(ViewKind.Mobile),
        ViewDesign.Linked(ViewKind.Mobile)) { Schema = CurrentSchema };

    public ViewDesign this[ViewKind view] => view switch
    {
        ViewKind.Mobile => Mobile,
        ViewKind.Tablet => Tablet,
        ViewKind.Desktop => Desktop,
        _ => Amp
    };

    public DesignViews With(ViewKind view, ViewDesign design) => view switch
    {
        ViewKind.Mobile => this with { Mobile = design },
        ViewKind.Tablet => this with { Tablet = design },
        ViewKind.Desktop => this with { Desktop = design },
        _ => this with { Amp = design }
    };

    /// <summary>
    /// The views of a request that are missing or not <see cref="ViewDesign.IsComplete"/> (all four when there are no
    /// views at all). A request body may leave any of them out, so ask before <see cref="Checked"/>.
    /// </summary>
    public static IReadOnlyList<ViewKind> Incomplete(DesignViews? views) =>
        [.. ViewKinds.All.Where(v => !ViewDesign.IsComplete(views?[v]))];

    /// <summary>
    /// The view whose own copy <paramref name="view"/> shows: itself when it is Own, else the end of its links (through
    /// any number of steps).
    /// </summary>
    public ViewKind SourceOf(ViewKind view)
    {
        var seen = new HashSet<ViewKind>();
        var current = view;
        while (this[current].LinkedTo is { } next)
        {
            if (!seen.Add(current)) throw new DomainException(Texts.T("The {0} view is linked in a loop.", view.Key()));
            current = next;
        }
        return current;
    }

    /// <summary>The view as it shows: its own copy, or the one of the view it is Linked to (through any number of steps).</summary>
    public ViewDesign Resolve(ViewKind view) => this[SourceOf(view)];

    /// <summary>
    /// The views an edit of <paramref name="view"/> reaches: the view itself and every view Linked to it, directly or
    /// through another Linked view, in the order of <see cref="ViewKinds.All"/>.
    /// </summary>
    public IReadOnlyList<ViewKind> Reach(ViewKind view) =>
        [.. ViewKinds.All.Where(v => v == view || Follows(v, view))];

    private bool Follows(ViewKind view, ViewKind target)
    {
        var seen = new HashSet<ViewKind>();
        for (var current = view; this[current].LinkedTo is { } next && seen.Add(current); current = next)
            if (next == target) return true;
        return false;
    }

    /// <summary>
    /// Every view's structural rules, migrated to the current schema (<see cref="ViewsMigration.Migrate"/>), and the
    /// rules between views: a view is not linked to itself, links never loop, and an Own view's base is another view.
    /// </summary>
    public DesignViews Checked()
    {
        var views = ViewsMigration.Migrate(new DesignViews(
            Mobile.Checked("The mobile view"),
            Tablet.Checked("The tablet view"),
            Desktop.Checked("The desktop view"),
            Amp.Checked("The AMP view"))
        {
            Schema = Schema,
            Format = PostFormats.Checked(Format)
        });
        foreach (var view in ViewKinds.All)
        {
            var design = views[view];
            if (design.LinkedTo == view) throw new DomainException(Texts.T("The {0} view cannot be linked to itself.", view.Key()));
            if (design.Mode == ViewMode.Own && design.Base is { } @base)
            {
                if (@base == view) throw new DomainException(Texts.T("The {0} view cannot be its own base.", view.Key()));
                if (!Enum.IsDefined(@base)) throw new DomainException(Texts.T("The base of the {0} view does not exist.", view.Key()));
            }
            views.SourceOf(view);
        }
        return views;
    }
}
