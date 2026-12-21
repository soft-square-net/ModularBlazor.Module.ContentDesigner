using System.Text.Json;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

/// <summary>
/// What <see cref="DisplaysToKeep"/> read: the displays (null: they could not be read), and whether one of those is a
/// display the design names, which stops the publication.
/// </summary>
public sealed record KeptDisplays(IReadOnlyList<PublishedDisplay>? Displays, bool NamedUnread = false);

/// <summary>
/// Reads the published displays a design's web pages can use, to keep with it as it is published
/// (<see cref="PostDesign.PublishedDisplays"/>): the display each placement names, the <c>default</c> of every content of
/// the post, and the displays those show the contents inside them with, on each screen (DynamicFields' own loader follows
/// them). A display DynamicFields has none of is left out. The AMP page keeps its block renderers, so what only its view
/// names is not read.
/// </summary>
internal static class DisplaysToKeep
{
    private static readonly Device[] Screens = [Device.Default, Device.Mobile, Device.Tablet, Device.Desktop];

    /// <param name="fields">The field versions kept with the design; a version that is not here has no starter display to follow.</param>
    /// <param name="nodeIds">The node id of each content id: a placement may name its content by either.</param>
    /// <param name="roots">The post as it is now, and as readers get it.</param>
    public static async Task<KeptDisplays> ReadAsync(IDisplaysApi displays, DesignViews views,
        IReadOnlyDictionary<(string Field, int Version), RenderField> fields, IReadOnlyDictionary<string, string> nodeIds,
        IReadOnlyList<RenderContent> roots, CancellationToken ct)
    {
        // The design is shown through a page display, which Content renders: none of its own blocks are drawn.
        if (views.Format is not null) return new KeptDisplays([]);

        var named = new HashSet<(string Node, string Display)>();
        foreach (var view in ViewKinds.All.Where(v => v != ViewKind.Amp).Select(views.SourceOf).Distinct())
            foreach (var placement in views[view].AllPlacements)
                if (placement.Display is { Length: > 0 } display && PartRef.Parse(placement.Part) is { Kind: PartKind.Content } part)
                    named.Add((nodeIds.GetValueOrDefault(part.Key) ?? part.Key, display));

        var source = new Source(displays, fields);
        var loader = new RenderCatalogLoader(source);
        var catalog = new RenderCatalog();

        async Task<bool> LoadAsync(IReadOnlyList<RenderContent> contents, string display)
        {
            try
            {
                foreach (var screen in Screens) await loader.LoadListAsync(contents, display, screen, ct, catalog);
                return true;
            }
            catch (Exception e) when (e is ExternalApiException or JsonException) { return false; }
        }

        var all = roots.SelectMany(Inside).ToList();
        foreach (var group in named.GroupBy(n => n.Display, n => n.Node))
        {
            var nodes = group.ToHashSet(StringComparer.Ordinal);
            var contents = all.Where(c => c.NodeId is { } id && nodes.Contains(id)).ToList();
            if (contents.Count > 0 && !await LoadAsync(contents, group.Key)) return new KeptDisplays(null, NamedUnread: true);
        }
        return await LoadAsync(all, DefaultDisplay) ? new KeptDisplays(source.Kept()) : new KeptDisplays(null);
    }

    private const string DefaultDisplay = soft.square.net.ContentDesigner.Rendering.Displays.DisplayRule.DefaultDisplay;

    private static IEnumerable<RenderContent> Inside(RenderContent node) =>
        (node.Children ?? []).SelectMany(c => Inside(c).Prepend(c));

    /// <summary>The loader's source over the module's port; it remembers every display it was given.</summary>
    private sealed class Source(IDisplaysApi displays, IReadOnlyDictionary<(string Field, int Version), RenderField> fields) : IRenderCatalogSource
    {
        /// <summary>The most displays one <c>POST /displays/resolve</c> is asked for, as DynamicFields' own client does.</summary>
        private const int Batch = 200;

        private readonly Dictionary<(string Field, string Key, int Revision), (SortedSet<int> Versions, ResolvedDisplay Display)> _kept = [];

        public Task<RenderField?> FieldAsync(string key, int version, CancellationToken ct = default) =>
            Task.FromResult(fields.GetValueOrDefault((key, version)));

        public async Task<IReadOnlyList<DisplayResolution>> ResolveAsync(IReadOnlyList<DisplayRequest> requests, CancellationToken ct = default)
        {
            var answers = new List<DisplayResolution>();
            foreach (var batch in requests.Chunk(Batch))
            {
                var asked = batch.Select(r => new DisplayRef(r.Field, r.Version, r.Display!)).ToList();
                var found = await displays.ReadAsync(asked, ct);
                foreach (var ask in asked)
                {
                    // One read by another key than the one asked is not that display (the loader takes it the same way).
                    var display = found.GetValueOrDefault(ask) is { IsDraft: false } d && d.Key == ask.Key ? d : null;
                    answers.Add(new DisplayResolution(ask.Field, ask.Version, ask.Key, display is not null, display is null ? [] : [display]));
                    if (display is null) continue;
                    var id = (ask.Field, ask.Key, display.Revision);
                    if (!_kept.TryGetValue(id, out var kept)) _kept[id] = kept = ([], display);
                    kept.Versions.Add(ask.Version);
                }
            }
            return answers;
        }

        public IReadOnlyList<PublishedDisplay> Kept() =>
            [.. _kept.OrderBy(k => k.Key.Field, StringComparer.Ordinal).ThenBy(k => k.Key.Key, StringComparer.Ordinal).ThenBy(k => k.Key.Revision)
                .Select(k => new PublishedDisplay(k.Key.Field, k.Key.Key, [.. k.Value.Versions],
                    JsonSerializer.SerializeToElement(k.Value.Display, RenderJson.Options)))];
    }
}
