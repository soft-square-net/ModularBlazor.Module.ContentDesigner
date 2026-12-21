using System.Text;
using System.Text.Json;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.DynamicFields.Rendering;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Host;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.DynamicFields.Rendering.Nodes;

namespace soft.square.net.ContentDesigner.Rendering.Displays;

/// <summary>A display kept with a published design, for one field version it serves.</summary>
public sealed record KeptDisplay(string Field, int Version, ResolvedDisplay Display);

/// <summary>A value a block has and its field requires, which the display the block shows through leaves out.</summary>
public sealed record LeftOutValue(string View, RenderBlock Block, string Display, RenderProperty Value);

/// <summary>
/// One page drawn through displays (views on published pages, phase 3): the field versions and display trees it was
/// published with, and what its values name (files, terms, authors, posts, embeds), all taken from the
/// <see cref="RenderDocument"/> and the <see cref="RenderSettings"/> the block renderers use, so a file has the same
/// public address either way. It says how each web view looks (<see cref="DesignOutputs"/> gives a design one page per
/// view when a display differs between them) and draws the blocks of one output (<see cref="For"/>).
/// </summary>
public sealed class PageDisplays
{
    private readonly RenderCatalog _catalog = new();
    private readonly List<KeptDisplay> _varying = [];
    private readonly RenderDocument _document;
    private readonly RenderSources _sources;

    public PageDisplays(RenderDocument document, RenderSettings settings, IEnumerable<RenderField> fields, IEnumerable<KeptDisplay> displays)
    {
        _document = document;
        foreach (var field in fields) _catalog.Add(field);
        foreach (var kept in displays)
        {
            // A display this server cannot draw whole is as if there were none: the block keeps its renderer.
            if (UnknownKinds(kept.Display).Count > 0) continue;
            _catalog.Add(kept.Field, kept.Version, kept.Display.Key, kept.Display);
            if (Screens.Select(s => Text(kept.Display.Trees.For(s))).Distinct().Count() > 1) _varying.Add(kept);
        }
        _sources = Sources(document, settings, _catalog);
    }

    private static readonly Device[] Screens = [Device.Mobile, Device.Tablet, Device.Desktop];

    /// <summary>The blocks of one output (<see cref="DesignOutputs"/>), as its device sees them; the responsive page's trees are the same on every device.</summary>
    public DisplayBlocks For(string output) => new(_catalog, _document.Culture, _sources, DeviceOf(output));

    /// <summary>
    /// How the blocks of a web view look, as text: which display each shows through and its tree on that device, without
    /// the nodes the view hides, and the trees of the displays inside it that differ by device. Two views with the same
    /// one can share a page. A node's tokens are not in it: they are written per breakpoint on one page.
    /// </summary>
    public string Look(RenderView view, string name)
    {
        var device = DeviceOf(name);
        var look = new StringBuilder();
        foreach (var (block, placement, inBody) in Shown(view))
        {
            var node = Node(block, placement, inBody);
            look.Append(block.Id).Append(':');
            if (Blocks.DisplayOf(node, amp: false) is { } display)
            {
                look.Append(display);
                if (_catalog.Display(block.FieldKey, block.FieldVersion, display) is { } found)
                    look.Append(Text(NodeOverrides.Without(found.Trees.For(device), HiddenIn(placement, inBody))));
            }
            foreach (var kept in _varying.Where(k => Inside(block).Any(b => b.FieldKey == k.Field && b.FieldVersion == k.Version)))
                look.Append('\n').Append(kept.Field).Append('/').Append(kept.Display.Key).Append(Text(kept.Display.Trees.For(device)));
            look.Append('\n');
        }
        return look.ToString();
    }

    /// <summary>
    /// The required values that blocks have and their display does not show in a web view: no node of its tree is bound to
    /// them, or the view hides those that are. A display with node kinds of its own may show any value, and an image's
    /// alternative text goes with the image, so neither is reported.
    /// </summary>
    public IEnumerable<LeftOutValue> LeftOut(RenderDesign design)
    {
        foreach (var name in DesignOutputs.WebViews)
            foreach (var (block, placement, inBody) in Shown(design.Web(name)!))
            {
                if (placement.Hidden || _catalog.Field(block.FieldKey, block.FieldVersion) is not { } field) continue;
                if (Blocks.DisplayOf(Node(block, placement, inBody), amp: false) is not { } key
                    || _catalog.Display(block.FieldKey, block.FieldVersion, key) is not { } display) continue;
                var nodes = Nodes(NodeOverrides.Without(display.Trees.For(DeviceOf(name)), HiddenIn(placement, inBody))).ToList();
                if (nodes.Any(n => !NodeKinds.BuiltIn.Contains(n.Kind))) continue;
                var bound = nodes.Select(n => n.Property).OfType<string>().ToHashSet(StringComparer.Ordinal);
                foreach (var value in field.Properties)
                    if (value.Required && !bound.Contains(value.Key) && !IsAlt(field, value)
                        && BlockContext.ValueTexts(block.Content, value.Key).Count > 0)
                        yield return new LeftOutValue(name, block, key, value);
            }
    }

    /// <summary>The node kinds of a display that nothing on this server draws (a kind only the studio registers).</summary>
    public static IReadOnlyList<string> UnknownKinds(ResolvedDisplay display)
    {
        var trees = display.Trees;
        return [.. new[] { trees.Default, trees.Mobile, trees.Tablet, trees.Desktop }.OfType<DisplayNode>().SelectMany(Nodes)
            .Select(n => n.Kind).Where(k => !NodeKinds.BuiltIn.Contains(k) && DisplayNodeRegistry.Loaded.Find(k) is null)
            .Distinct(StringComparer.Ordinal)];
    }

    private DisplayBlocks Blocks => field ??= For(DesignOutputs.Responsive);

    /// <summary>A view's contents with the placement each shows in: those placed by name, then the rest in its body.</summary>
    private IEnumerable<(RenderBlock Block, RenderPlacement Placement, bool InBody)> Shown(RenderView view)
    {
        const string content = "content:";
        var named = view.Placements.Where(p => p.Part.StartsWith(content, StringComparison.Ordinal))
            .Select(p => (Block: _document.Contents.FirstOrDefault(b => b.Id == p.Part[content.Length..] || b.NodeId == p.Part[content.Length..]), Placement: p))
            .Where(p => p.Block is not null).ToList();
        foreach (var (block, placement) in named) yield return (block!, placement, false);
        if (view.Placements.FirstOrDefault(p => RenderPlacement.IsBody(p.Part)) is not { } body) yield break;
        var ids = named.Select(n => n.Block!.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var block in _document.Contents.Where(b => !ids.Contains(b.Id))) yield return (block, body, true);
    }

    private static BlockNode Node(RenderBlock block, RenderPlacement placement, bool inBody) =>
        new(block, NoAttributes, [], new Dictionary<string, IReadOnlyDictionary<string, object>>(), new HashSet<string>())
        {
            Display = inBody ? null : placement.Display,
            InBody = inBody,
            Templated = !inBody && placement.BlockTemplate is not null && placement.Display is null
        };

    private static IReadOnlySet<string> HiddenIn(RenderPlacement placement, bool inBody) =>
        inBody ? new HashSet<string>() : (placement.Nodes ?? []).Where(n => n.Hidden).Select(n => n.Node).ToHashSet(StringComparer.Ordinal);

    private static IEnumerable<RenderBlock> Inside(RenderBlock block) => (block.Children ?? []).SelectMany(c => Inside(c).Prepend(c));

    private static IEnumerable<DisplayNode> Nodes(DisplayNode node) => (node.Nodes ?? []).SelectMany(Nodes).Prepend(node);

    private static bool IsAlt(RenderField field, RenderProperty value) =>
        value.Key == "alt" || value.Key.EndsWith("Alt", StringComparison.Ordinal)
        || (value.SchemaProperty == "description" && field.SchemaType.EndsWith("ImageObject", StringComparison.Ordinal));

    private static Device DeviceOf(string output) => output switch
    {
        DesignOutputs.Tablet => Device.Tablet,
        DesignOutputs.Desktop => Device.Desktop,
        _ => Device.Mobile
    };

    private static string Text(DisplayNode node) => JsonSerializer.Serialize(node, RenderJson.Options);

    private static readonly IReadOnlyDictionary<string, object> NoAttributes = new Dictionary<string, object>();

    /// <summary>What the values name, as the display renderer looks it up: the same addresses and names the block renderers write.</summary>
    private static RenderSources Sources(RenderDocument document, RenderSettings settings, IRenderCatalog catalog)
    {
        var files = new Dictionary<string, RenderFile>(StringComparer.Ordinal);
        foreach (var id in document.Contents.SelectMany(b => RenderNeeds.Collect(DisplayRule.ToContent(b), catalog).Assets))
            if (!files.ContainsKey(id))
            {
                var asset = settings.Asset(id, document.Assets);
                files[id] = new RenderFile(asset.Url, ContentType: asset.EncodingFormat, Width: asset.Width, Height: asset.Height);
            }

        Dictionary<string, RenderConcept> Named(string kind)
        {
            var prefix = RenderTerm.Key(kind, "");
            return (document.Terms ?? new Dictionary<string, RenderTerm>()).Where(t => t.Key.StartsWith(prefix, StringComparison.Ordinal))
                .ToDictionary(t => t.Key[prefix.Length..], t => new RenderConcept(t.Value.Name, Url: t.Value.Url), StringComparer.Ordinal);
        }
        var authors = new Dictionary<string, RenderPerson>(StringComparer.Ordinal);
        foreach (var author in Named("Author").Values) authors[author.Name] = new RenderPerson(author.Name, author.Url);

        return new RenderSources
        {
            Files = files,
            Concepts = Named("Keyword"),
            Terms = Named("Term"),
            Authors = authors,
            Posts = document.Posts?.ToDictionary(p => p.Key, p => new RenderPost(p.Value.Title, p.Value.Url, p.Value.Summary,
                p.Value.Image is { } image ? new RenderImage(p.Key, image.Width ?? 0, image.Height ?? 0, Url: image.Url) : null, Live: p.Value.Live), StringComparer.Ordinal),
            Embeds = document.Embeds,
            EmbedProviders = document.EmbedProviders
        };
    }
}
