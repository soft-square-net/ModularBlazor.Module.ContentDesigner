using soft.square.net.WebApi.Modules.ContentDesigner.Core;
namespace soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;

/// <summary>
/// The four views of a design (a post's, or a document template's). A view may inherit another; inheritance never
/// loops. One content tree, four designs: views reorder, hide, span and restyle the same parts.
/// </summary>
public sealed record DesignViews(ViewDesign Mobile, ViewDesign Tablet, ViewDesign Desktop, ViewDesign Amp)
{
    /// <summary>
    /// The format the post is shown in (<see cref="PostFormats"/>: a page display of its kind, <c>full</c> or
    /// <c>full-…</c>), or null: the post shows its own arrangement (the four views). The studio's Formats panel sets it
    /// (one undo step); a published design that names one is rendered through that display. The views are kept, so
    /// clearing it brings the arrangement back.
    /// </summary>
    public string? Format { get; init; }

    /// <summary>The starter section on Mobile; Tablet and Desktop inherit it, and so does AMP.</summary>
    public static DesignViews Starter { get; } = new(
        ViewDesign.Starter,
        ViewDesign.Inherit(ViewKind.Mobile),
        ViewDesign.Inherit(ViewKind.Mobile),
        ViewDesign.Inherit(ViewKind.Mobile));

    /// <summary><see cref="ViewDesign.StarterFor"/> on Mobile; Tablet, Desktop and AMP inherit it.</summary>
    public static DesignViews StarterFor(IReadOnlyList<KindValue> values) => new(
        ViewDesign.StarterFor(values),
        ViewDesign.Inherit(ViewKind.Mobile),
        ViewDesign.Inherit(ViewKind.Mobile),
        ViewDesign.Inherit(ViewKind.Mobile));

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

    /// <summary>The view as it shows: its own design, or the one it inherits (through any number of steps).</summary>
    public ViewDesign Resolve(ViewKind view)
    {
        var seen = new HashSet<ViewKind>();
        var current = view;
        while (this[current].InheritsFrom is { } from)
        {
            if (!seen.Add(current)) throw new DomainException(Texts.T("The {0} view inherits in a loop.", view.Key()));
            current = from;
        }
        return this[current];
    }

    /// <summary>Every view's structural rules, and inheritance without loops.</summary>
    public DesignViews Checked()
    {
        var views = new DesignViews(
            Mobile.Checked("The mobile view"),
            Tablet.Checked("The tablet view"),
            Desktop.Checked("The desktop view"),
            Amp.Checked("The AMP view"))
        {
            Format = PostFormats.Checked(Format)
        };
        foreach (var view in ViewKinds.All)
        {
            if (views[view].InheritsFrom == view) throw new DomainException(Texts.T("The {0} view cannot inherit from itself.", view.Key()));
            views.Resolve(view);
        }
        return views;
    }
}
