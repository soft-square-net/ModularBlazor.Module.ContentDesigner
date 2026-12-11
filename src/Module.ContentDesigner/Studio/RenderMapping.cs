using soft.square.net.ContentDesigner.Rendering;
using soft.square.net.ContentDesigner.Rendering.Model;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// The studio's design and the workspace's document in ContentDesigner.Rendering's terms, so the canvas renders the same
/// Razor components as the server's pages, live, with no round trip.
/// </summary>
public static class RenderMapping
{
    /// <summary>The four views with their inheritance resolved, their displays named and their (not migrated) block templates attached.</summary>
    public static RenderDesign Design(DViews views, IReadOnlyDictionary<int, RenderBlockTemplate>? blockTemplates = null)
    {
        RenderView View(string view)
        {
            var design = DesignEditor.Resolve(views, view);
            return new RenderView(
                [.. design.AllRegions.Select(r => new RenderRegion(r.Id, r.Kind, r.ParentId, r.Order, r.Hidden, r.Span, r.Tokens))],
                [.. design.AllPlacements.Select(p => new RenderPlacement(p.Part, p.RegionId, p.Order, p.Hidden, p.Span, p.Tokens,
                    // A placement that names a display shows through it: its old block template is only the migration's way back.
                    p.Display is null && p.BlockTemplateId is { } id && blockTemplates?.TryGetValue(id, out var t) == true ? t : null,
                    p.Display, p.Block is { } block ? new RenderBlockPart(block.Template, block.Data) : null))]);
        }
        return new RenderDesign(View(Views.Mobile), View(Views.Tablet), View(Views.Desktop), View(Views.Amp));
    }

    /// <summary>
    /// The page the canvas shows for a view: the web views as one responsive page (the device frame's width picks the
    /// breakpoint through the editorial pack's container queries), AMP as its own arrangement with the web renderers.
    /// </summary>
    /// <param name="editable">The parts the caller may edit in place now (null: none, the studio is read only).</param>
    public static PageModel Page(RenderDocument document, RenderDesign design, string view, Func<string, bool>? editable = null) =>
        Decorate(Views.IsWeb(view)
            // While the web views share one tree they merge into the responsive page. Once one is forked (its own regions or
            // parts, an ad slot added in Desktop only), each view draws its own blocks, as the server serves it.
            ? DesignOutputs.SharesOneTree(design) ? ResponsiveMerge.Merge(document, design) : ResponsiveMerge.Single(document, design.Web(view.ToLowerInvariant())!)
            : ResponsiveMerge.Single(document, design.Amp), editable);

    /// <summary>
    /// Adds MudCanvas's attributes to every node, so a click selects it: <c>data-block-id</c> (the selection id:
    /// <c>region:{id}</c>, <c>prop:{key}</c>, <c>content:{id}</c>), <c>data-block-type</c> and <c>data-block-label</c> (the chip),
    /// <c>data-container</c> on regions. Blocks that come through the <c>body</c> name their content too. A part whose element is
    /// one plain text value (<see cref="TextParts"/>) that <paramref name="editable"/> allows gets <c>data-has-text</c>, so a
    /// double-click edits it in place, and <c>data-edit-key</c>, the value's key.
    /// </summary>
    public static PageModel Decorate(PageModel page, Func<string, bool>? editable = null)
    {
        Dictionary<string, object> Editable(Dictionary<string, object> attributes)
        {
            var id = (string)attributes["data-block-id"];
            if (editable is not null && editable(id) && TextParts.KeyOf(page.Document, id) is { } key)
            {
                attributes["data-has-text"] = "true";
                attributes["data-edit-key"] = key;
            }
            return attributes;
        }

        PageNode Node(PageNode node) => node switch
        {
            RegionNode region => region with
            {
                Attributes = With(region.Attributes, DesignEditor.RegionPrefix + region.Id, region.Kind.ToLowerInvariant(),
                    $"{StudioText.RegionKind(region.Kind)} · {region.Id}", container: true, empty: region.Children.Count == 0),
                Children = [.. region.Children.Select(Node)]
            },
            PropNode prop => prop with { Attributes = Editable(With(prop.Attributes, "prop:" + prop.Key, "value", prop.Key)) },
            BlockNode block => block with
            {
                Attributes = Editable(With(block.Attributes, "content:" + block.Block.Id, block.Block.FieldKey, Label(block.Block.FieldKey)))
            },
            TemplateNode template => template with
            {
                Attributes = With(template.Attributes, DesignEditor.BlockPrefix + template.Id, template.Template, StudioText.BlockLabel(template.Template))
            },
            _ => node
        };
        return page with { Children = [.. page.Children.Select(Node)] };
    }

    private static Dictionary<string, object> With(IReadOnlyDictionary<string, object> attributes, string id, string type, string label,
        bool container = false, bool empty = false)
    {
        var result = new Dictionary<string, object>(attributes, StringComparer.Ordinal)
        {
            ["data-block-id"] = id,
            ["data-block-type"] = type,
            ["data-block-label"] = label
        };
        if (container) result["data-container"] = "true";
        if (empty) result["data-empty"] = "true";
        return result;
    }

    /// <summary>
    /// The render settings of the studio: files show through Storage's short-lived links (<paramref name="links"/>);
    /// any other asset value gets the gateway's address (the API's origin, not the client's).
    /// </summary>
    public static RenderSettings Settings(Uri? apiBase, StudioAssetLinks? links = null)
    {
        var template = new RenderSettings().AssetUrlTemplate;
        var settings = apiBase is null
            ? new RenderSettings()
            : new RenderSettings { AssetUrlTemplate = new Uri(apiBase, template.TrimStart('/')).ToString().Replace("%7Bid%7D", "{id}") };
        return links is null ? settings : settings with { Resolve = links.Resolve };
    }

    /// <summary>
    /// One block alone, as a page (the library picker's preview, the Contents and Toolbox tiles): a section holding only
    /// that block, with <paramref name="template"/> applied when given, shown through <paramref name="display"/> (a
    /// DynamicFields display key: the Templates pane's cards) when given.
    /// </summary>
    public static PageModel Preview(RenderDocument document, RenderBlock block, RenderBlockTemplate? template = null, string? display = null) =>
        ResponsiveMerge.Single(document with { Contents = [block] }, new RenderView(
            [new RenderRegion("preview", "Section")], [new RenderPlacement("content:" + block.Id, "preview", BlockTemplate: template, Display: display)]));

    /// <summary>"block.video" → "Video".</summary>
    public static string Label(string fieldKey)
    {
        var name = fieldKey[(fieldKey.LastIndexOf('.') + 1)..].Replace('-', ' ').Replace('_', ' ');
        return name.Length == 0 ? fieldKey : L[char.ToUpperInvariant(name[0]) + name[1..]];
    }
}
