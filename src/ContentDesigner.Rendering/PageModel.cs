using soft.square.net.ContentDesigner.Rendering.Model;

namespace soft.square.net.ContentDesigner.Rendering;

/// <summary>A node of the page to render: a region, a root value or a block, with its token attributes.</summary>
public abstract record PageNode(IReadOnlyDictionary<string, object> Attributes);

public sealed record RegionNode(string Id, string Kind, IReadOnlyDictionary<string, object> Attributes, IReadOnlyList<PageNode> Children)
    : PageNode(Attributes);

public sealed record PropNode(string Key, IReadOnlyDictionary<string, object> Attributes) : PageNode(Attributes);

/// <summary>
/// A block. <see cref="PartOrder"/> and <see cref="PartAttributes"/> come from the block templates of the views: the
/// order of its inner parts and, per part, the <c>data-mb-hidden</c> attributes of the views that hide it.
/// <see cref="Display"/> is the DynamicFields display its placement names (null: the field's default);
/// <see cref="InBody"/> says it shows through the <c>body</c> part rather than a placement of its own.
/// </summary>
public sealed record BlockNode(
    RenderBlock Block,
    IReadOnlyDictionary<string, object> Attributes,
    IReadOnlyList<string> PartOrder,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, object>> PartAttributes,
    IReadOnlySet<string> HiddenEverywhere) : PageNode(Attributes)
{
    public string? Display { get; init; }
    public bool InBody { get; init; }

    /// <summary>A web view still names a block template for it, and no display (<see cref="Displays.DisplayRule"/>).</summary>
    public bool Templated { get; init; }

    /// <summary>
    /// The node overrides of its placement in each view of the page, for the display it shows through. A block renderer
    /// has them in <see cref="PartAttributes"/> instead, by the value each node shows.
    /// </summary>
    public IReadOnlyList<Displays.ViewNodes> NodeOverrides { get; init; } = [];
}

/// <summary>A block the design holds itself (<c>block:{id}</c>): a template of <see cref="BlockCatalog"/> and its data.</summary>
public sealed record TemplateNode(string Id, string Template, System.Text.Json.JsonElement Data, IReadOnlyDictionary<string, object> Attributes)
    : PageNode(Attributes);

/// <summary>The page: the document and its tree of regions.</summary>
public sealed record PageModel(RenderDocument Document, IReadOnlyList<PageNode> Children, bool Amp);
