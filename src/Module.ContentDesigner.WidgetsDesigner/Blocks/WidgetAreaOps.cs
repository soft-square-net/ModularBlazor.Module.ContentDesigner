using System.Text.Json;
using System.Text.Json.Nodes;
using soft.square.net.Module.ContentDesigner.WidgetsDesigner.Contracts;
using soft.square.net.ModularBlazor.Abstractions.Shell;

namespace soft.square.net.Module.ContentDesigner.WidgetsDesigner.Blocks;

/// <summary>
/// The studio layout operation of the pane's "insert area block" button and where it goes. The list is applied through
/// <c>IStudioHandle.ApplyLayoutAsync</c>, so it is one Undo step and all or nothing. Pure, so it is tested without a studio.
/// </summary>
public static class WidgetAreaOps
{
    public const string RegionPrefix = "region:";

    private static readonly string[] SideRegions = ["side", "aside"];

    /// <summary>The block's data: <c>{ "area": "post.sidebar" }</c>.</summary>
    public static JsonElement Data(string area) => JsonSerializer.SerializeToElement(new JsonObject { ["area"] = area });

    public static bool IsArea(string? area) => area is not null && WidgetsDesignerKeys.Areas.Contains(area);

    public static StudioLayoutOp Add(string regionId, int? index, string area) =>
        StudioLayoutOp.Insert(RegionPrefix + regionId, index, Part(area));

    /// <summary>The insert's value: <c>{ "template": "widget-area", "data": { "area": … } }</c>.</summary>
    public static JsonElement Part(string area) => JsonSerializer.SerializeToElement(
        new JsonObject { ["template"] = WidgetsDesignerKeys.Template, ["data"] = JsonNode.Parse(Data(area).GetRawText()) });

    /// <summary>
    /// Where a new block of <paramref name="area"/> goes: the sidebar to the end of the side region when the view has one (else the
    /// selected or first region), the area after the body to the end of the main region (else the selected or first one).
    /// </summary>
    /// <returns>The region and the index (<c>null</c> = the end of the region); <c>null</c> when the view has no region.</returns>
    public static (string Region, int? Index)? Place(string area, IReadOnlyList<string> regions, string? selected)
    {
        var fallback = selected is not null && regions.Contains(selected) ? selected : regions.FirstOrDefault();
        if (fallback is null) return null;
        if (area == WidgetsDesignerKeys.Sidebar)
            return (SideRegions.FirstOrDefault(regions.Contains) ?? fallback, null);
        return (regions.Contains("main") ? "main" : fallback, null);
    }
}
