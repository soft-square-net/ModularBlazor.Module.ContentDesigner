namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>A toolbar group (Navigate, Edit, Insert, View, Check, Publish, Window) and how many buttons it has.</summary>
public sealed record ToolbarGroup(string Id, int Buttons, int FixedWidth = 0, int Labeled = 0);

/// <summary>What fits: the groups shown, the groups folded into the "⋯" menu, and whether the buttons carry labels.</summary>
public sealed record ToolbarFit(IReadOnlyList<string> Visible, IReadOnlyList<string> Folded, bool Labels, bool Narrow = false, bool GroupLabels = false);

/// <summary>
/// The grouped toolbar's fitting (new studio layout plan, S3): button labels from 1100 px (a 1440 px window with the app's
/// sidebar leaves the studio about 1128), the groups' names and the views' names from 1280 px, icons with tooltips below; when
/// the groups do not fit, they fold into the "⋯" menu from the end, Window first, then Check (then Insert; the rest never
/// fold). The widths are estimates in pixels: the toolbar is measured, not laid out twice.
/// </summary>
public static class ToolbarFolding
{
    public const string Navigate = "navigate", Edit = "edit", Insert = "insert", View = "view", Check = "check", Publish = "publish", Window = "window";

    /// <summary>The groups in toolbar order.</summary>
    public static readonly IReadOnlyList<string> Order = [Navigate, Edit, Insert, View, Check, Publish, Window];

    /// <summary>The order groups fold in (the first goes first).</summary>
    public static readonly IReadOnlyList<string> FoldOrder = [Window, Check, Insert];

    public const int LabelsFrom = 1100;
    public const int GroupLabelsFrom = 1280;

    /// <summary>Below this width the studio is a phone's: one pane at a time, and the toolbar may take more than one row.</summary>
    public const int MobileBelow = 700;

    public static bool IsMobile(int width) => width < MobileBelow;
    public const int IconWidth = 34;
    public const int LabeledWidth = 84;
    public const int OverflowWidth = 40;
    public const int GroupGap = 12;

    public static ToolbarFit Fit(IReadOnlyList<ToolbarGroup> groups, int width)
    {
        var labels = width >= LabelsFrom;
        int Width(ToolbarGroup g) => g.FixedWidth + (labels ? g.Labeled * LabeledWidth + (g.Buttons - g.Labeled) * IconWidth : g.Buttons * IconWidth) + GroupGap;
        var shown = groups.ToList();
        var folded = new List<ToolbarGroup>();
        int Total() => shown.Sum(Width) + (folded.Count > 0 ? OverflowWidth : 0);
        foreach (var id in FoldOrder)
        {
            if (Total() <= width) break;
            if (shown.FirstOrDefault(g => g.Id == id) is { } group)
            {
                shown.Remove(group);
                folded.Add(group);
            }
        }
        return new ToolbarFit([.. shown.Select(g => g.Id)], [.. folded.Select(g => g.Id)], labels, IsMobile(width), width >= GroupLabelsFrom);
    }
}
