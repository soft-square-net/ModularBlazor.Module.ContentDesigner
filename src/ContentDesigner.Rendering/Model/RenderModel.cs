using System.Text.Json;

namespace soft.square.net.ContentDesigner.Rendering.Model;

/// <summary>A region of a view (section, row or column), as the renderer gets it.</summary>
public sealed record RenderRegion(
    string Id,
    string Kind,
    string? ParentId = null,
    int Order = 0,
    bool Hidden = false,
    string? Span = null,
    IReadOnlyDictionary<string, string>? Tokens = null);

/// <summary>A block template a placement applies: inner part order, hidden parts, tokens.</summary>
public sealed record RenderBlockTemplate(
    IReadOnlyList<string>? PartOrder = null,
    IReadOnlyList<string>? HiddenParts = null,
    IReadOnlyDictionary<string, string>? Tokens = null);

/// <summary>
/// The look of one node of a content's display in one view (the studio's canvas toolbar): its override
/// <see cref="Tokens"/> and whether the view <see cref="Hidden"/> hides it. <see cref="Property"/> is the value the node
/// shows (the display node's <c>property</c>), which is how the page's block renderers find it: they mark each value's
/// element through <see cref="BlockContext.Part"/>. A node that shows no value (a stack, a link) has none, and the page
/// leaves its override out.
/// </summary>
public sealed record RenderNodeOverride(
    string Node,
    string? Property = null,
    IReadOnlyDictionary<string, string>? Tokens = null,
    bool Hidden = false);

/// <summary>
/// Where one part (<c>prop:{key}</c>, <c>content:{id}</c>, <c>body</c>; <c>items</c> is the body's old name) shows in a
/// view. <see cref="Display"/>: the DynamicFields display a content shows through (null: its field's default).
/// <see cref="Nodes"/>: the overrides of single nodes of that display in this view.
/// </summary>
public sealed record RenderPlacement(
    string Part,
    string RegionId,
    int Order = 0,
    bool Hidden = false,
    string? Span = null,
    IReadOnlyDictionary<string, string>? Tokens = null,
    RenderBlockTemplate? BlockTemplate = null,
    string? Display = null,
    RenderBlockPart? Block = null,
    IReadOnlyList<RenderNodeOverride>? Nodes = null)
{
    public const string Body = "body";
    public const string LegacyItems = "items";

    /// <summary>Whether a part names the body (<c>body</c>, or <c>items</c> in designs saved before Displays D2).</summary>
    public static bool IsBody(string? part) => part is Body or LegacyItems;
}

/// <summary>What a <c>block:{id}</c> part shows: a template of <see cref="BlockCatalog"/> and its data.</summary>
public sealed record RenderBlockPart(string Template, JsonElement Data);

/// <summary>One view, inheritance already resolved.</summary>
public sealed record RenderView(IReadOnlyList<RenderRegion> Regions, IReadOnlyList<RenderPlacement> Placements)
{
    public static RenderView Empty { get; } = new([], []);
}

/// <summary>The four views of a design, resolved.</summary>
public sealed record RenderDesign(RenderView Mobile, RenderView Tablet, RenderView Desktop, RenderView Amp)
{
    /// <summary>A web view by its key: <c>mobile</c>, <c>tablet</c> or <c>desktop</c> (null for any other).</summary>
    public RenderView? Web(string view) => view switch
    {
        DesignOutputs.Mobile => Mobile,
        DesignOutputs.Tablet => Tablet,
        DesignOutputs.Desktop => Desktop,
        _ => null
    };
}

/// <summary>
/// One content of the post (a DynamicFields node): <see cref="Id"/> is the id the design names it by (Content's
/// content id; the node id when there is none), <see cref="Content"/> its values, <see cref="Style"/> its own style
/// (token → value, or token → { base, md, ... }).
/// </summary>
public sealed record RenderBlock(
    string Id,
    string NodeId,
    string FieldKey,
    int FieldVersion,
    JsonElement Content,
    JsonElement Style,
    IReadOnlyList<RenderBlock>? Children = null);

/// <summary>A file the post shows: its public URL and, when known, its size (AMP needs one) and type.</summary>
public sealed record RenderAsset(string Url, int? Width = null, int? Height = null, string? EncodingFormat = null);

/// <summary>
/// What the renderer knows of a root value: its DynamicFields kind (Text, Asset, Date, ...) and label, and a Reference
/// value's relation (Mentions, Citation, IsPartOf; null: Mentions).
/// </summary>
public sealed record RenderValue(string Kind, string? Label = null, bool Multiple = false, string? Relation = null);

/// <summary>
/// A Keywords concept or a Taxonomies term a value names by id: its name in the page's language and, when the site has
/// pages for them, its address.
/// </summary>
public sealed record RenderTerm(string Name, string? Url = null)
{
    /// <summary>The key of <see cref="RenderDocument.Terms"/>: the value's kind (Keyword or Term) and the id.</summary>
    public static string Key(string kind, string id) => kind + ":" + id;
}

/// <summary>
/// A post a Reference value names, as readers get it now: its headline, its absolute address (null when it is not live
/// or the site has none), summary and lead image. <see cref="Live"/> false: it was unpublished (no link). A value whose
/// post is not in <see cref="RenderDocument.Posts"/> shows the headline it was picked with.
/// </summary>
public sealed record RenderReferencedPost(string Title, string? Url = null, string? Summary = null, RenderAsset? Image = null, bool Live = true);

/// <summary>
/// One post of a post list block: its title, address and summary, and its HTML in the block's list display (null: the
/// title and summary are drawn instead).
/// </summary>
public sealed record RenderPostItem(string Title, string Url, string? Summary = null, string? Html = null);

/// <summary>
/// What a <c>block.posts</c> block shows: the posts, the list display they were rendered in, whether their HTML is AMP
/// markup, and the heading level of an item's title (one below the block's heading).
/// </summary>
public sealed record RenderPostList(string Display, int HeadingLevel, IReadOnlyList<RenderPostItem> Items, bool Amp = false);

/// <summary>
/// The post as the renderer gets it: its root values (<see cref="Root"/>, with <see cref="Values"/> describing them
/// when known), its contents in reading order, its culture and direction, and its URLs and JSON-LD. <see cref="Terms"/>:
/// the names (and addresses) of the Keyword and Term values, by <see cref="RenderTerm.Key"/>; an id not there is left out.
/// <see cref="PostLists"/>: the posts of each post list block, by block id; null: not read (the studio's canvas), and
/// each block says what it will list. <see cref="Posts"/>: the posts the Reference values name, by post id.
/// <see cref="Embeds"/>: the oEmbed title and author of the addresses block.embed holds (DynamicFields' preview), by
/// address; <see cref="EmbedProviders"/>: the providers the tenant allows now (null: all; another shows as a link).
/// </summary>
public sealed record RenderDocument(
    string Kind,
    string Culture,
    string Title,
    JsonElement Root,
    IReadOnlyList<RenderBlock> Contents,
    string Direction = "ltr",
    string? Description = null,
    string? CanonicalUrl = null,
    string? AmpUrl = null,
    string? JsonLd = null,
    IReadOnlyDictionary<string, RenderValue>? Values = null,
    IReadOnlyDictionary<string, RenderAsset>? Assets = null,
    IReadOnlyDictionary<string, RenderTerm>? Terms = null,
    IReadOnlyDictionary<string, RenderPostList>? PostLists = null,
    soft.square.net.DynamicFields.Rendering.Head.PageHeadResult? Head = null,
    IReadOnlyDictionary<string, RenderReferencedPost>? Posts = null,
    IReadOnlyDictionary<string, soft.square.net.DynamicFields.Rendering.Host.RenderEmbed>? Embeds = null,
    IReadOnlySet<string>? EmbedProviders = null)
{
    /// <summary>Arabic, Hebrew, Persian, Urdu and the other right-to-left languages.</summary>
    public static string DirectionOf(string culture)
    {
        var language = culture.Split('-', 2)[0].ToLowerInvariant();
        return language is "ar" or "he" or "fa" or "ur" or "ps" or "sd" or "ug" or "yi" or "dv" or "ckb" ? "rtl" : "ltr";
    }
}

/// <summary>Site-wide render settings.</summary>
/// <summary>What the studio draws for an ad slot: the caption in the box and the height it reserves (pixels; null: the stripes' own).</summary>
public sealed record AdSlotPreview(string Caption, int? Height);

public sealed record RenderSettings
{
    /// <summary>The stylesheets of the canonical page: MudTail's core (palette) and its editorial pack.</summary>
    public IReadOnlyList<string> Stylesheets { get; init; } =
    [
        "/_content/soft.square.net.UI.MudTail/css/mudtail.min.css",
        "/_content/soft.square.net.UI.MudTail/css/packs/editorial.min.css"
    ];

    /// <summary>
    /// The tenant's brand (the branding core module's colors and font): the AMP page, which has no theme stylesheet, uses
    /// it instead of MudTail's default palette (<see cref="soft.square.net.ContentDesigner.Rendering.Amp.AmpStyles.For"/>). Null: the default palette.
    /// </summary>
    public RenderTheme? Theme { get; init; }

    /// <summary>
    /// The studio's drawing of an ad slot (a striped box with a caption, as high as the slot reserves): null on every published page,
    /// where the slot is the empty marker and the site decides. Only the studio sets it, so it never changes a page's output.
    /// </summary>
    public Func<AdSlotData, AdSlotPreview?>? AdPreview { get; init; }

    /// <summary>The URL of an asset the document does not describe; <c>{id}</c> is the asset id.</summary>
    public string AssetUrlTemplate { get; init; } = "/api/storage/items/{id}/content";

    /// <summary>
    /// The studio's own addresses, ahead of everything else (Storage's short-lived links, for the pages it shows in the
    /// browser): null for an id it has nothing for. The server never sets it, so published pages never carry such a link.
    /// </summary>
    public Func<string, RenderAsset?>? Resolve { get; init; }

    public RenderAsset Asset(string id, IReadOnlyDictionary<string, RenderAsset>? known) =>
        Resolve?.Invoke(id)
        ?? (known is not null && known.TryGetValue(id, out var asset)
            ? asset
            : new RenderAsset(AssetUrlTemplate.Replace("{id}", Uri.EscapeDataString(id), StringComparison.Ordinal)));
}

/// <summary>
/// A tenant's brand as a page without the theme's stylesheet (AMP) needs it: <see cref="Primary"/> and
/// <see cref="Secondary"/> (<c>#rrggbb</c>, MudTail's <c>--mud-palette-primary</c> and <c>--mud-palette-secondary</c>) and
/// <see cref="Font"/> (a CSS font-family list, the body's and headings' font). Null fields keep the default.
/// </summary>
public sealed record RenderTheme(string? Primary = null, string? Secondary = null, string? Font = null)
{
    private static readonly System.Text.RegularExpressions.Regex Hex = new("^#(?:[0-9a-fA-F]{6}|[0-9a-fA-F]{3})$");

    // Letters, digits, spaces, commas, quotes, dots, dashes and underscores: a font-family list, never anything that
    // could end a rule or the style element.
    private static readonly System.Text.RegularExpressions.Regex Family = new(@"^[\p{L}\p{N} ,'""._-]{1,200}$");

    /// <summary>The brand with every value a stylesheet can't safely take left out; null when nothing is left.</summary>
    public RenderTheme? Safe()
    {
        var safe = new RenderTheme(
            Primary is { } p && Hex.IsMatch(p) ? p.ToLowerInvariant() : null,
            Secondary is { } s && Hex.IsMatch(s) ? s.ToLowerInvariant() : null,
            Font is { } f && Family.IsMatch(f.Trim()) ? f.Trim() : null);
        return safe is { Primary: null, Secondary: null, Font: null } ? null : safe;
    }
}
