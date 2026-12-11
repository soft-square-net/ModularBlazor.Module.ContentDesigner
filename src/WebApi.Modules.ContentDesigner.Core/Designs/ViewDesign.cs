using soft.square.net.WebApi.Modules.ContentDesigner.Core;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;

[JsonConverter(typeof(JsonStringEnumConverter<RegionKind>))]
public enum RegionKind
{
    Section,
    Row,
    Column
}

/// <summary>
/// A region of a view: a section, a row or a column. Regions are this module's own layout, never DynamicFields fields.
/// <see cref="Order"/> places it among its parent's children (regions and placements share one order).
/// </summary>
public sealed record Region(
    string Id,
    RegionKind Kind,
    string? ParentId = null,
    int Order = 0,
    bool Hidden = false,
    string? Span = null,
    IReadOnlyDictionary<string, string>? Tokens = null);

/// <summary>
/// Where one part shows in a view: its region, its order among the region's children, whether the view hides it, the
/// columns it spans, its style tokens (the placement's overrides) and, for a content, the DynamicFields
/// <see cref="Display"/> of its field it shows through (null: the field's <c>default</c> display). A content resolves:
/// the placement's display → the field's <c>default</c> display → a custom block renderer → the starter layout.
/// <see cref="BlockTemplateId"/> is the block template it named before displays replaced them (Displays D2): kept as
/// the way back from the one-time migration, and still applied by the server's page renderer.
/// <see cref="Nodes"/> are the overrides of single nodes inside the content's display (the canvas toolbar, SEO rollout
/// wave 7a), applied after the display and its device tree: <c>{ placement, view, node, tokens }</c>, the view being
/// the <see cref="ViewDesign"/> that holds the placement. <see cref="Tokens"/> may set the override tokens
/// (<see cref="OverrideTokens"/>: weight and custom colors too).
/// </summary>
public sealed record Placement(
    string Part,
    string RegionId,
    int Order = 0,
    bool Hidden = false,
    string? Span = null,
    IReadOnlyDictionary<string, string>? Tokens = null,
    int? BlockTemplateId = null,
    string? Display = null,
    IReadOnlyList<NodeOverride>? Nodes = null,
    BlockPart? Block = null)
{
    public const int MaxNodes = 100;

    [JsonIgnore] public IReadOnlyList<NodeOverride> AllNodes => Nodes ?? [];

    /// <summary>The override of one node of the display, or null.</summary>
    public NodeOverride? NodeOf(string node) => AllNodes.FirstOrDefault(n => n.Node == node);
}

/// <summary>
/// What a <c>block:{id}</c> part is: a <see cref="Template"/> of the studio's block catalog (<c>ContentDesigner.Rendering</c>'s
/// <c>BlockCatalog</c>, which a client module can add to: Core holds no list of templates, only their id's shape) and its
/// <see cref="Data"/>, a JSON object. The design holds it, so it is part of the one Undo step that inserted it, and every view
/// that shares the structure shows it. The renderers check the data again before they write it (the page is the boundary).
/// </summary>
public sealed record BlockPart(string Template, JsonElement Data)
{
    public const int MaxDataBytes = 16 * 1024;

    /// <summary>Whether <paramref name="template"/> can name a template: lowercase words joined by '-', up to 40 characters.</summary>
    public static bool IsTemplateId(string? template) =>
        template is { Length: > 0 and <= 40 } && System.Text.RegularExpressions.Regex.IsMatch(template, "^[a-z][a-z0-9]*(-[a-z0-9]+)*$");
}

/// <summary>
/// The look of one node inside a content's display on this page, in one view: its style <see cref="Tokens"/> (any
/// override token but <c>level</c>) and whether this view <see cref="Hidden"/> hides it. <see cref="Node"/> is the
/// node's stable <c>id</c> in the display (DynamicFields keeps it across revisions). Role nodes (title, lead image,
/// byline, date) are never hidden: the studio refuses it, as it knows the display.
/// </summary>
public sealed record NodeOverride(string Node, IReadOnlyDictionary<string, string>? Tokens = null, bool Hidden = false)
{
    public const int MaxNodeIdLength = 64;

    /// <summary>A node id DynamicFields would keep: 1 to 64 characters, no spaces, no quotes, no '&lt;'.</summary>
    public static bool IsNodeId(string? id) =>
        id is { Length: > 0 and <= MaxNodeIdLength } && id.All(c => !char.IsWhiteSpace(c) && c is not ('"' or '\'' or '<' or '>' or '\\'));

    /// <summary>An override that changes nothing.</summary>
    [JsonIgnore] public bool IsEmpty => !Hidden && (Tokens is null || Tokens.Count == 0);
}

/// <summary>
/// One view's arrangement of a post: regions and the placements of its parts. Its <see cref="Mode"/> says where they
/// come from (views schema 2, <see cref="ViewsMigration"/>):
/// <list type="bullet">
/// <item><see cref="ViewMode.Linked"/>: the view follows <see cref="Base"/> live and has no regions or placements of its own.</item>
/// <item><see cref="ViewMode.Own"/>: the view keeps its own copy. <see cref="Base"/> is the view it was copied from (null
/// for the view everything starts from, Mobile) and <see cref="BaseVersion"/> that base's version then
/// (<see cref="ViewsMigration.VersionOf"/>), so a re-sync can tell what changed in the base since.</item>
/// </list>
/// <see cref="InheritsFrom"/> is the schema-1 name of a Linked view's base. It is still read (a view without a
/// <see cref="Mode"/> is migrated from it) and written alongside <see cref="Mode"/> and <see cref="Base"/> for one release
/// (decision 3 of the views plan, 2026-12-11), then removed.
/// </summary>
public sealed record ViewDesign(
    IReadOnlyList<Region>? Regions = null,
    IReadOnlyList<Placement>? Placements = null,
    ViewKind? InheritsFrom = null,
    ViewMode? Mode = null,
    ViewKind? Base = null,
    string? BaseVersion = null)
{
    /// <summary>The longest <see cref="BaseVersion"/> a view keeps.</summary>
    public const int MaxBaseVersionLength = 64;

    /// <summary>
    /// Whether the view follows another one: <see cref="ViewMode.Linked"/>, or, for a view not migrated yet (no
    /// <see cref="Mode"/>), one that <see cref="InheritsFrom"/> another.
    /// </summary>
    [JsonIgnore] public bool IsLinked => Mode == ViewMode.Linked || (Mode is null && InheritsFrom is not null);

    /// <summary>The view a Linked view follows (null for an Own view).</summary>
    [JsonIgnore] public ViewKind? LinkedTo => !IsLinked ? null : Mode == ViewMode.Linked ? Base ?? InheritsFrom : InheritsFrom;

    /// <summary>A view that follows <paramref name="base"/> live.</summary>
    public static ViewDesign Linked(ViewKind @base) => new(InheritsFrom: @base, Mode: ViewMode.Linked, Base: @base);

    public const int MaxRegions = 200;
    public const int MaxPlacements = 1000;
    public const int MaxDepth = 4;
    public const int MaxIdLength = 64;

    [JsonIgnore] public IReadOnlyList<Region> AllRegions => Regions ?? [];
    [JsonIgnore] public IReadOnlyList<Placement> AllPlacements => Placements ?? [];

    /// <summary>
    /// Whether a view read from a request is whole enough to check: no region or placement is null or lacks the ids the
    /// rules read.
    /// </summary>
    public static bool IsComplete(ViewDesign? view) =>
        view is not null
        && view.AllRegions.All(r => r is { Id: not null })
        && view.AllPlacements.All(p => p is { Part: not null, RegionId: not null });

    /// <summary>One section with every content in reading order: what a post with no template starts with.</summary>
    public static ViewDesign Starter { get; } = new(
        [new Region("main", RegionKind.Section, Tokens: new Dictionary<string, string> { ["layout"] = "standard" })],
        [new Placement("prop:headline", "main", 0), new Placement(PartRef.BodyText, "main", 1)]);

    /// <summary>
    /// The starter for a kind with these root values: one section with the headline, then every other value the kind
    /// requires and its main image (schema.org <c>image</c>), in the kind's order, then every content. The design checks
    /// want each required value shown in each view, so a new design passes them as it is. Without the kind's values
    /// (DynamicFields did not answer) it is <see cref="Starter"/>.
    /// </summary>
    public static ViewDesign StarterFor(IReadOnlyList<KindValue> values)
    {
        if (values.Count == 0) return Starter;
        var parts = values
            .Where(v => v.Key == HeadlineKey || v.Required || v.SchemaProperty == ImageProperty)
            .Select(v => v.Key)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(key => key == HeadlineKey ? 0 : 1) // stable: the rest keep the kind's order
            .Select(PartRef.Prop)
            .Append(PartRef.Body)
            .Select((part, order) => new Placement(part.ToString(), "main", order));
        return new([.. Starter.AllRegions], [.. parts]);
    }

    private const string HeadlineKey = "headline";
    private const string ImageProperty = "image";

    /// <summary>The schema-1 name of <see cref="Linked"/>.</summary>
    public static ViewDesign Inherit(ViewKind from) => Linked(from);

    /// <summary>
    /// The structural rules (a broken one throws <see cref="DomainException"/>, so a design is always well formed):
    /// region ids unique, parents exist, no cycles, at most <see cref="MaxDepth"/> levels; each part placed at most
    /// once and in an existing region; tokens and spans the editorial pack knows. Whether the parts exist in the post
    /// and the view reads well are checks (<see cref="DesignRules"/>), reported as problems.
    /// </summary>
    public ViewDesign Checked(string where)
    {
        if (LinkedTo is { } linked)
        {
            if (AllRegions.Count > 0 || AllPlacements.Count > 0)
                throw new DomainException(Texts.T("{0} is linked to the {1} view, so it has no regions or placements of its own.", where, linked.Key()));
            return Mode is null ? this : Linked(linked);
        }
        if (Mode == ViewMode.Linked) throw new DomainException(Texts.T("{0} is linked but names no view to follow.", where));
        if (BaseVersion is { } version && (version.Length > MaxBaseVersionLength || !version.All(char.IsAsciiHexDigitLower)))
            throw new DomainException(Texts.T("{0}: the base version is a hash of at most {1} lowercase hex digits.", where, MaxBaseVersionLength));
        if (AllRegions.Count > MaxRegions) throw new DomainException(Texts.T("{0} has more than {1} regions.", where, MaxRegions));
        if (AllPlacements.Count > MaxPlacements) throw new DomainException(Texts.T("{0} has more than {1} placements.", where, MaxPlacements));

        var regions = new Dictionary<string, Region>(StringComparer.Ordinal);
        var checkedRegions = new List<Region>();
        foreach (var region in AllRegions)
        {
            if (string.IsNullOrWhiteSpace(region.Id) || region.Id.Length > MaxIdLength || region.Id.Trim() != region.Id)
                throw new DomainException(Texts.T("{0}: a region id is 1 to {1} characters, without spaces around.", where, MaxIdLength));
            if (!regions.TryAdd(region.Id, region)) throw new DomainException(Texts.T("{0}: the region id '{1}' is used twice.", where, region.Id));
            if (!StyleTokens.IsSpan(region.Span)) throw new DomainException(Texts.T("{0}: region '{1}' spans 1 to {2} columns or 'full'.", where, region.Id, StyleTokens.MaxSpan));
            checkedRegions.Add(region with { Tokens = StyleTokens.Checked(region.Tokens, $"{where}, region '{region.Id}'") });
        }
        foreach (var region in AllRegions)
        {
            var depth = 1;
            for (var parent = region.ParentId; parent is not null; parent = regions[parent].ParentId)
            {
                if (!regions.ContainsKey(parent)) throw new DomainException(Texts.T("{0}: region '{1}' is in '{2}', which does not exist.", where, region.Id, parent));
                if (parent == region.Id || ++depth > MaxDepth)
                    throw new DomainException(Texts.T("{0}: region '{1}' is nested in itself or deeper than {2} levels.", where, region.Id, MaxDepth));
            }
        }

        var parts = new HashSet<string>(StringComparer.Ordinal);
        var checkedPlacements = new List<Placement>();
        foreach (var placement in AllPlacements)
        {
            var part = PartRef.Parse(placement.Part);
            if (!parts.Add(part.ToString())) throw new DomainException(Texts.T("{0}: '{1}' is placed twice.", where, part));
            if (!regions.ContainsKey(placement.RegionId)) throw new DomainException(Texts.T("{0}: '{1}' is in region '{2}', which does not exist.", where, part, placement.RegionId));
            if (!StyleTokens.IsSpan(placement.Span)) throw new DomainException(Texts.T("{0}: '{1}' spans 1 to {2} columns or 'full'.", where, part, StyleTokens.MaxSpan));
            if ((part.Kind == PartKind.Block) != (placement.Block is not null))
                throw new DomainException(part.Kind == PartKind.Block
                    ? Texts.T("{0}: '{1}' is a block of the design and needs its template and data.", where, part)
                    : Texts.T("{0}: only a 'block:' part has a template and data, not '{1}'.", where, part));
            if (placement.Block is { } block)
            {
                if (!BlockPart.IsTemplateId(block.Template)) throw new DomainException(Texts.T("{0}: '{1}' names '{2}', which is not a template id (lowercase words joined by '-').", where, part, block.Template));
                if (block.Data.ValueKind != JsonValueKind.Object || block.Data.GetRawText().Length > BlockPart.MaxDataBytes)
                    throw new DomainException(Texts.T("{0}: the data of '{1}' is a JSON object of at most {2} characters.", where, part, BlockPart.MaxDataBytes));
            }
            if (placement.BlockTemplateId is not null && part.Kind != PartKind.Content)
                throw new DomainException(Texts.T("{0}: only a content takes a block template, not '{1}'.", where, part));
            if (placement.Display is not null && part.Kind != PartKind.Content)
                throw new DomainException(Texts.T("{0}: only a content shows through a display, not '{1}'.", where, part));
            if (placement.Display is not null && !DisplayKeys.IsKey(placement.Display))
                throw new DomainException(Texts.T("{0}: '{1}' is not a display key (lowercase words joined by '-', such as card or list-item).", where, placement.Display));
            checkedPlacements.Add(placement with
            {
                Part = part.ToString(),
                Tokens = OverrideTokens.Checked(placement.Tokens, $"{where}, '{part}'"),
                Nodes = CheckedNodes(placement, part, where)
            });
        }
        return new ViewDesign(checkedRegions, checkedPlacements, Mode: Mode, Base: Mode == ViewMode.Own ? Base : null,
            BaseVersion: Mode == ViewMode.Own ? BaseVersion : null);
    }

    private static IReadOnlyList<NodeOverride>? CheckedNodes(Placement placement, PartRef part, string where)
    {
        if (placement.AllNodes.Count == 0) return null;
        if (part.Kind != PartKind.Content) throw new DomainException(Texts.T("{0}: only a content has nodes to override, not '{1}'.", where, part));
        if (placement.AllNodes.Count > Placement.MaxNodes) throw new DomainException(Texts.T("{0}: '{1}' overrides more than {2} nodes.", where, part, Placement.MaxNodes));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var nodes = new List<NodeOverride>();
        foreach (var node in placement.AllNodes)
        {
            if (node is null || !NodeOverride.IsNodeId(node.Node))
                throw new DomainException(Texts.T("{0}: '{1}' names a node without an id (1 to {2} characters, no spaces or quotes).", where, part, NodeOverride.MaxNodeIdLength));
            if (!seen.Add(node.Node)) throw new DomainException(Texts.T("{0}: '{1}' overrides the node '{2}' twice.", where, part, node.Node));
            var tokens = OverrideTokens.Checked(node.Tokens, $"{where}, '{part}', node '{node.Node}'", node: true);
            if (!node.Hidden && tokens.Count == 0) continue; // an empty override is dropped
            nodes.Add(node with { Tokens = tokens.Count == 0 ? null : tokens });
        }
        return nodes.Count == 0 ? null : nodes;
    }

    public Placement? PlacementOf(PartRef part)
    {
        var text = part.ToString();
        return AllPlacements.FirstOrDefault(p => p.Part == text);
    }

    /// <summary>Whether a region, or one it is in, is hidden.</summary>
    public bool RegionHidden(string regionId)
    {
        for (var region = AllRegions.FirstOrDefault(r => r.Id == regionId); region is not null;
             region = region.ParentId is null ? null : AllRegions.FirstOrDefault(r => r.Id == region.ParentId))
            if (region.Hidden) return true;
        return false;
    }

    /// <summary>A placement shows in this view: neither it nor a region it is in is hidden.</summary>
    public bool Shows(Placement placement) => !placement.Hidden && !RegionHidden(placement.RegionId);
}
