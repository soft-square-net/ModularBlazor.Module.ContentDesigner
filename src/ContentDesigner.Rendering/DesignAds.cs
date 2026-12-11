using soft.square.net.ContentDesigner.Rendering.Model;

namespace soft.square.net.ContentDesigner.Rendering;

/// <summary>What a design's ad blocks mean for the pages it publishes.</summary>
public static class DesignAds
{
    /// <summary>
    /// The design without the blocks of a catalog category (<see cref="BlockCategories.Ads"/>): a render asked for
    /// <c>ads=none</c>, such as the reader app's, never gets a marker. Everything else is the same object.
    /// </summary>
    public static RenderDesign Without(this RenderDesign design, string category) =>
        design.Mobile.Placements.Any(p => InCategory(p, category)) || design.Tablet.Placements.Any(p => InCategory(p, category))
        || design.Desktop.Placements.Any(p => InCategory(p, category)) || design.Amp.Placements.Any(p => InCategory(p, category))
            ? new RenderDesign(Without(design.Mobile, category), Without(design.Tablet, category), Without(design.Desktop, category), Without(design.Amp, category))
            : design;

    private static RenderView Without(RenderView view, string category) =>
        view.Placements.Any(p => InCategory(p, category)) ? view with { Placements = [.. view.Placements.Where(p => !InCategory(p, category))] } : view;

    private static bool InCategory(RenderPlacement placement, string category) =>
        placement.Block is { } block && BlockCatalog.Find(block.Template)?.Category == category;

    /// <summary>
    /// The ad blocks each distinct web page shows, by kind (<c>{ "top-banner": 1, "in-article": 1 }</c>), keyed by the output's name
    /// (<see cref="DesignOutputs.Of"/>): a hidden block is not counted; an output with none is left out. The responsive page is
    /// counted from Mobile, the base: its views share one tree.
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> Counts(RenderDesign design, IReadOnlyList<string> outputs)
    {
        var result = new Dictionary<string, IReadOnlyDictionary<string, int>>(StringComparer.Ordinal);
        foreach (var output in outputs)
        {
            var view = output == DesignOutputs.Responsive ? design.Mobile : design.Web(output);
            if (view is null) continue;
            var kinds = view.Placements
                .Where(p => !p.Hidden && p.Block is { Template: BlockCatalog.AdSlot })
                .Select(p => AdSlot.Read(p.Block!.Data)?.Kind)
                .OfType<string>()
                .GroupBy(k => k, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            if (kinds.Count > 0) result[output] = kinds;
        }
        return result;
    }
}
