namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>A toolbar group (Navigate, Edit, Insert, View, Check, Publish, Window) and how many buttons it has.</summary>
public sealed record ToolbarGroup(string Id, int Buttons, int FixedWidth = 0);

/// <summary>What fits: the groups shown and the groups folded into the "⋯" menu.</summary>
public sealed record ToolbarFit(IReadOnlyList<string> Visible, IReadOnlyList<string> Folded, bool Narrow = false);

/// <summary>
/// The grouped toolbar's fitting (new studio layout plan, S3): every button is an icon with a tooltip; when the groups do
/// not fit, they fold into the "⋯" menu from the end, Window first, then Check (then Insert; the rest never fold). The
/// widths are estimates in pixels: the toolbar is measured, not laid out twice.
/// </summary>
public static class ToolbarFolding
{
    public const string Navigate = "navigate", Edit = "edit", Insert = "insert", View = "view", Check = "check", Publish = "publish", Window = "window";

    /// <summary>The groups in toolbar order.</summary>
    public static readonly IReadOnlyList<string> Order = [Navigate, Edit, Insert, View, Check, Publish, Window];

    /// <summary>The order groups fold in (the first goes first).</summary>
    public static readonly IReadOnlyList<string> FoldOrder = [Window, Check, Insert];

    /// <summary>Below this width the studio is a phone's: one pane at a time, and the toolbar may take more than one row.</summary>
    public const int MobileBelow = 700;

    public static bool IsMobile(int width) => width < MobileBelow;
    public const int IconWidth = 34;
    public const int OverflowWidth = 40;
    public const int GroupGap = 12;

    public static ToolbarFit Fit(IReadOnlyList<ToolbarGroup> groups, int width)
    {
        int Width(ToolbarGroup g) => g.FixedWidth + g.Buttons * IconWidth + GroupGap;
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
        return new ToolbarFit([.. shown.Select(g => g.Id)], [.. folded.Select(g => g.Id)], IsMobile(width));
    }
}
