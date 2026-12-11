using System.Text.Json;
using soft.square.net.ContentDesigner.Rendering.Model;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// Where a new block of a module goes when the designer adds it from the toolbox or drops it: an ad slot is kind-aware (its
/// caption says where the page shows it), every other block stays where the designer put it. A top banner opens the main
/// region (the Site shows it before the body), a rail goes to the side region when the view has one, an anchor and an
/// in-article slot stay where they were put. Pure, so the rule is tested without a browser.
/// </summary>
public static class BlockPlacement
{
    private static readonly string[] SideRegions = ["side", "aside"];

    /// <summary>The region and the index a block of <paramref name="template"/> with <paramref name="data"/> goes to, given where the designer put it.</summary>
    public static (string Region, int Index) For(DView design, string template, JsonElement data, string region, int index)
    {
        if (template != BlockCatalog.AdSlot || AdSlot.Read(data) is not { } ad) return (region, index);
        switch (ad.Kind)
        {
            case AdSlot.TopBanner:
                var main = DesignEditor.FindRegion(design, "main") is not null ? "main" : region;
                return (main, 0);
            case AdSlot.Rail:
                var side = SideRegions.FirstOrDefault(r => DesignEditor.FindRegion(design, r) is not null);
                return side is null ? (region, index) : (side, int.MaxValue);
            default:
                return (region, index);
        }
    }
}
