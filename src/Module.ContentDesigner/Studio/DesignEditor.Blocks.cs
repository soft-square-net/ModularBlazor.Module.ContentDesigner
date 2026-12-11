using System.Text.Json;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>Changing what a block part holds (a block is one thing in every view that places it).</summary>
public static partial class DesignEditor
{
    /// <summary>
    /// Sets the data of a block part (<c>block:{template}-{n}</c>) to <paramref name="data"/> (already checked against the
    /// template by the caller). The part keeps its id, its region, its order and the view's settings (hidden, span, tokens);
    /// every view that places the part gets the same data, as a block is one thing in every view (ResponsiveMerge takes the
    /// data from the first view that has it).
    /// </summary>
    public static DViews SetBlockData(DViews views, string view, string part, JsonElement data)
    {
        var shown = Resolve(views, view);
        if (FindPlacement(shown, part)?.Block is not { } block)
            throw new EditException(L["The {0} view has no block '{1}'.", Views.Label(view), part]);
        var changed = false;
        var result = views;
        foreach (var name in Views.All)
        {
            var design = views[name];
            if (design.AllPlacements.FirstOrDefault(p => p.Part == part)?.Block is not { } own || own.Template != block.Template) continue;
            if (JsonElement.DeepEquals(own.Data, data)) continue;
            result = result.With(name, design with
            {
                Placements = [.. design.AllPlacements.Select(p => p.Part == part ? p with { Block = own with { Data = data } } : p)]
            });
            changed = true;
        }
        return changed ? result : views;
    }
}
