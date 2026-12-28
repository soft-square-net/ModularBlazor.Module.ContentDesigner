using System.Text.Json;
using System.Text.Json.Serialization;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Studio;

// The studio's own copy of a design, immutable, in the API's JSON shape (Core's ViewDesign): edits make new values, so
// undo keeps snapshots and the canvas compares by reference. It converts to and from the generated client's types by JSON.

/// <summary>A region of a view: a section, a row or a column.</summary>
public sealed record DRegion(
    string Id,
    string Kind,
    string? ParentId = null,
    int Order = 0,
    bool Hidden = false,
    string? Span = null,
    IReadOnlyDictionary<string, string>? Tokens = null);

/// <summary>
/// Where a part (<c>prop:{key}</c>, <c>content:{id}</c>, <c>body</c>) shows in a view; for a content, also the
/// overrides of single nodes of its display (<see cref="Nodes"/>, by node id).
/// </summary>
public sealed record DPlacement(
    string Part,
    string RegionId,
    int Order = 0,
    bool Hidden = false,
    string? Span = null,
    IReadOnlyDictionary<string, string>? Tokens = null,
    int? BlockTemplateId = null,
    string? Display = null,
    IReadOnlyList<DNode>? Nodes = null,
    DBlock? Block = null)
{
    [JsonIgnore] public IReadOnlyList<DNode> AllNodes => Nodes ?? [];

    public DNode? NodeOf(string node) => AllNodes.FirstOrDefault(n => n.Node == node);

    /// <summary>Whether the placement overrides anything a display could hold (its tokens or a node's).</summary>
    [JsonIgnore] public bool HasOverrides => Tokens is { Count: > 0 } || AllNodes.Count > 0;
}

/// <summary>What a <c>block:{id}</c> part is: a template of the studio's catalog and its data (Core's BlockPart).</summary>
public sealed record DBlock(string Template, JsonElement Data);

/// <summary>The look of one node of a content's display on this page, in one view (Core's NodeOverride).</summary>
public sealed record DNode(string Node, IReadOnlyDictionary<string, string>? Tokens = null, bool Hidden = false)
{
    [JsonIgnore] public bool IsEmpty => !Hidden && (Tokens is null || Tokens.Count == 0);
}

/// <summary>
/// One view (Core's ViewDesign, views schema 2): <see cref="Mode"/> <c>Linked</c> follows <see cref="Base"/> and has no
/// regions or placements; <c>Own</c> keeps its own, copied from <see cref="Base"/> (null for the view the others start
/// from) at <see cref="BaseVersion"/>. A copy the studio makes while editing (<see cref="DesignEditor.Detach"/>) has no
/// base version yet: the server takes the base's version when it is saved. <see cref="InheritsFrom"/> is the schema-1 name
/// of a Linked view's base, kept in step for one release.
/// </summary>
public sealed record DView(IReadOnlyList<DRegion>? Regions = null, IReadOnlyList<DPlacement>? Placements = null, string? InheritsFrom = null,
    string? Mode = null, string? Base = null, string? BaseVersion = null)
{
    public const string Linked = "Linked";
    public const string Own = "Own";

    [JsonIgnore] public IReadOnlyList<DRegion> AllRegions => Regions ?? [];
    [JsonIgnore] public IReadOnlyList<DPlacement> AllPlacements => Placements ?? [];

    /// <summary>Whether the view follows another one (Linked; or, not migrated yet, one that inherits).</summary>
    [JsonIgnore] public bool Inherits => Mode == Linked || (Mode is null && InheritsFrom is not null);

    /// <summary>The view a Linked view follows, or null.</summary>
    [JsonIgnore] public string? LinkedTo => !Inherits ? null : Mode == Linked ? Base ?? InheritsFrom : InheritsFrom;

    /// <summary>A view that follows <paramref name="from"/> live.</summary>
    public static DView Inherit(string from) => new(InheritsFrom: from, Mode: Linked, Base: from);
}

/// <summary>The four views.</summary>
public sealed record DViews(DView Mobile, DView Tablet, DView Desktop, DView Amp)
{
    /// <summary>The views' schema (2: Linked and Own views); the server migrates older ones as it reads them.</summary>
    public int? Schema { get; init; }

    /// <summary>The format the post is shown in (a page display, <c>full</c> or <c>full-…</c>), or null: this arrangement.</summary>
    public string? Format { get; init; }

    public DView this[string view] => view switch
    {
        Views.Mobile => Mobile,
        Views.Tablet => Tablet,
        Views.Desktop => Desktop,
        Views.Amp => Amp,
        _ => throw new ArgumentOutOfRangeException(nameof(view), view, "Not a view.")
    };

    public DViews With(string view, DView design) => view switch
    {
        Views.Mobile => this with { Mobile = design },
        Views.Tablet => this with { Tablet = design },
        Views.Desktop => this with { Desktop = design },
        Views.Amp => this with { Amp = design },
        _ => throw new ArgumentOutOfRangeException(nameof(view), view, "Not a view.")
    };
}

/// <summary>The view keys, as the API's JSON names them ("Mobile") and as the routes do ("mobile").</summary>
public static class Views
{
    public const string Mobile = "Mobile";
    public const string Tablet = "Tablet";
    public const string Desktop = "Desktop";
    public const string Amp = "Amp";

    public static IReadOnlyList<string> All { get; } = [Mobile, Tablet, Desktop, Amp];

    /// <summary>The views that merge into one responsive page and share one region tree.</summary>
    public static IReadOnlyList<string> Web { get; } = [Mobile, Tablet, Desktop];

    public static bool IsWeb(string view) => view != Amp;

    /// <summary>The view's name in the UI's language.</summary>
    public static string Label(string view) => view == Amp ? "AMP" : L[view];

    /// <summary>MudCanvas's device key.</summary>
    public static string Device(string view) => view.ToLowerInvariant();

    public static ViewKind Kind(string view) => Enum.Parse<ViewKind>(view);
}

/// <summary>
/// The style tokens a design may set: the platform's style vocabulary, the <c>soft.square.net.DesignTokens</c> package's
/// table (generated from UI.MudTail's <c>design-tokens.json</c>; the server checks the same one).
/// </summary>
public static class Tokens
{
    /// <summary>The theme colors (<c>foreground</c>, <c>background</c>): tokens the theme maps, never a raw color.</summary>
    public static IReadOnlyList<string> Colors => soft.square.net.DesignTokens.StyleTable.Colors;

    /// <summary>The theme's fonts (<c>font</c>).</summary>
    public static IReadOnlyList<string> Fonts => soft.square.net.DesignTokens.StyleTable.Fonts;

    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Values => soft.square.net.DesignTokens.StyleTable.Values;

    /// <summary>
    /// What kind of choice a token is: a theme <c>color</c>, a theme <c>font</c>, a <c>scale</c> step, a <c>count</c>, or a
    /// plain <c>token</c> (DynamicFields' style types; its catalog's <c>styleTypes</c> serves the same sets).
    /// </summary>
    public static string TypeOf(string token) => soft.square.net.DesignTokens.StyleTable.TypeOf(token);

    /// <summary>The tokens offered for a region: its layout ones.</summary>
    public static IReadOnlyList<string> ForRegion { get; } = ["layout", "columns", "rows", "width", "spacing", "align", "tone", "background"];

    public static IReadOnlyList<string> Spans { get; } = ["full", "1", "2", "3", "4", "5", "6", "7", "8", "9", "10", "11", "12"];

    public static bool IsKnown(string token, string value) => Values.TryGetValue(token, out var values) && values.Contains(value);

    public static bool IsSpan(string? span) =>
        span is null || span == "full" || (int.TryParse(span, out var n) && n is >= 1 and <= 12 && n.ToString() == span);

    // ───────────── overrides (the canvas toolbar) ─────────────

    public const string Weight = "weight";

    /// <summary>The weights (<c>normal</c>, <c>bold</c>): a shared token since 2026-12-08, so a display's tree holds it too.</summary>
    public static IReadOnlyList<string> Weights => Values[Weight];

    /// <summary>The tokens the toolbar sets on a node of a display: the shared ones a node takes, and the page's own.</summary>
    public static IReadOnlyList<string> ForNode { get; } = ["tone", "foreground", "background", "size", "fontSize", "font", "align", "width", "spacing", "radius", "shadow", "textShadow"];

    /// <summary>Whether an override may set the token to the value; inside a display (<paramref name="node"/>) never <c>level</c>.</summary>
    public static bool IsOverride(string token, string value, bool node = false) =>
        !(node && token == "level")
        && IsKnown(token, value);
}

/// <summary>JSON between the generated client's types and the studio's.</summary>
public static class StudioJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Converters = { new JsonStringEnumConverter() }
    };

    public static TTo Convert<TTo>(object value) =>
        JsonSerializer.Deserialize<TTo>(JsonSerializer.Serialize(value, value.GetType(), Options), Options)
        ?? throw new JsonException($"Could not read a {typeof(TTo).Name}.");

    public static DViews From(DesignViews views) => Normalized(Convert<DViews>(views));

    /// <summary>The views with the body part under its current name (designs saved before Displays D2 call it <c>items</c>).</summary>
    public static DViews Normalized(DViews views)
    {
        static DView View(DView view) =>
            view.AllPlacements.Any(p => p.Part == DesignEditor.LegacyItems)
                ? view with { Placements = [.. view.AllPlacements.Select(p => p.Part == DesignEditor.LegacyItems ? p with { Part = DesignEditor.Body } : p)] }
                : view;
        return new DViews(View(views.Mobile), View(views.Tablet), View(views.Desktop), View(views.Amp)) { Format = views.Format, Schema = views.Schema };
    }

    public static DesignViews ToApi(DViews views) => Convert<DesignViews>(views);
}
