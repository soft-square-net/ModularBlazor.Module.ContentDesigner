using soft.square.net.ContentDesigner.Rendering.Displays;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

/// <summary>
/// The field versions and displays a page is drawn through: those kept with a published design
/// (<see cref="PostDesign.PublishedFields"/>, <see cref="PostDesign.PublishedDisplays"/>), or a draft's as they are now,
/// for its checks. Nothing here is read from DynamicFields while a reader waits.
/// </summary>
public sealed class SavedDisplays(IReadOnlyCollection<RenderField> fields, IReadOnlyList<PublishedDisplay> displays)
{
    private readonly IReadOnlyList<KeptDisplay> _displays = Read(displays);

    public PageDisplays On(RenderDocument document, RenderSettings settings) => new(document, settings, fields, _displays);

    /// <summary>The displays with node kinds this server cannot draw, each once, with those kinds.</summary>
    public IEnumerable<(KeptDisplay Display, IReadOnlyList<string> Kinds)> Undrawable() =>
        _displays.DistinctBy(d => (d.Field, d.Display.Key, d.Display.Revision)).Select(d => (d, PageDisplays.UnknownKinds(d.Display))).Where(d => d.Item2.Count > 0);

    private static IReadOnlyList<KeptDisplay> Read(IReadOnlyList<PublishedDisplay> displays)
    {
        var read = new List<KeptDisplay>();
        foreach (var kept in displays)
        {
            ResolvedDisplay? display;
            try { display = kept.Display.Deserialize<ResolvedDisplay>(RenderJson.Options); }
            catch (JsonException) { continue; } // as one that was not kept
            if (display is { Key: not null, Trees.Default: not null })
                read.AddRange(kept.Versions.Select(v => new KeptDisplay(kept.Field, v, display)));
        }
        return read;
    }
}
