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

/// <summary>One view: its regions and placements, or the view it inherits (then it has neither).</summary>
public sealed record DView(IReadOnlyList<DRegion>? Regions = null, IReadOnlyList<DPlacement>? Placements = null, string? InheritsFrom = null)
{
    [JsonIgnore] public IReadOnlyList<DRegion> AllRegions => Regions ?? [];
    [JsonIgnore] public IReadOnlyList<DPlacement> AllPlacements => Placements ?? [];
    [JsonIgnore] public bool Inherits => InheritsFrom is not null;

    public static DView Inherit(string from) => new(InheritsFrom: from);
}

/// <summary>The four views.</summary>
public sealed record DViews(DView Mobile, DView Tablet, DView Desktop, DView Amp)
{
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

/// <summary>The style tokens a design may set: UI.MudTail's editorial pack (the server checks the same list).</summary>
public static class Tokens
{
    // Declared before Values, which uses them (static initializers run in order).
    /// <summary>The theme colors (<c>foreground</c>, <c>background</c>): tokens the theme maps, never a raw color.</summary>
    public static IReadOnlyList<string> Colors { get; } = ["primary", "secondary", "surface", "text", "muted", "accent", "inverse", "brand-1", "brand-2"];

    /// <summary>The theme's fonts (<c>font</c>).</summary>
    public static IReadOnlyList<string> Fonts { get; } = ["body", "heading", "serif", "sans", "mono"];

    private static IReadOnlyList<string> Counts => ["1", "2", "3", "4", "5", "6", "7", "8", "9", "10", "11", "12"];

    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Values { get; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
    {
        ["width"] = ["content", "wide", "full", "half", "third"],
        ["align"] = ["start", "center", "end"],
        ["spacing"] = ["none", "sm", "md", "lg", "xl"],
        ["tone"] = ["default", "muted", "accent", "inverse"],
        ["size"] = ["sm", "md", "lg", "xl"],
        ["level"] = ["h1", "h2", "h3", "h4", "h5", "h6"],
        ["aspect"] = ["auto", "1-1", "4-3", "3-2", "16-9", "21-9", "3-4", "9-16"],
        ["columns"] = Counts,
        ["layout"] = ["standard", "wide", "full"],
        // The typed tokens (DynamicFields v2 P2): theme colors only, theme fonts, the type scale, rows.
        ["foreground"] = Colors,
        ["background"] = Colors,
        ["font"] = Fonts,
        ["fontSize"] = ["xs", "sm", "md", "lg", "xl", "2xl", "3xl", "4xl"],
        ["rows"] = Counts
    };

    /// <summary>
    /// What kind of choice a token is: a theme <c>color</c>, a theme <c>font</c>, a <c>scale</c> step, a <c>count</c>, or a
    /// plain <c>token</c> (DynamicFields' style types; its catalog's <c>styleTypes</c> serves the same sets).
    /// </summary>
    public static string TypeOf(string token) => token switch
    {
        "foreground" or "background" => "color",
        "font" => "font",
        "fontSize" => "scale",
        "columns" or "rows" => "count",
        _ => "token"
    };

    /// <summary>The tokens offered for a region: its layout ones.</summary>
    public static IReadOnlyList<string> ForRegion { get; } = ["layout", "columns", "rows", "width", "spacing", "align", "tone", "background"];

    public static IReadOnlyList<string> Spans { get; } = ["full", "1", "2", "3", "4", "5", "6", "7", "8", "9", "10", "11", "12"];

    public static bool IsKnown(string token, string value) => Values.TryGetValue(token, out var values) && values.Contains(value);

    public static bool IsSpan(string? span) =>
        span is null || span == "full" || (int.TryParse(span, out var n) && n is >= 1 and <= 12 && n.ToString() == span);

    // ───────────── overrides (the canvas toolbar) ─────────────

    public const string Weight = "weight";
    public const string Color = "color";
    public const string ColorDark = "color-dark";

    /// <summary>The weights an override may set (not in the shared vocabulary yet: the page alone styles it).</summary>
    public static IReadOnlyList<string> Weights { get; } = ["normal", "bold"];

    /// <summary>Tokens only a page's overrides hold: a display's tree can't (DynamicFields refuses them).</summary>
    public static IReadOnlySet<string> PageOnly { get; } = new HashSet<string>(StringComparer.Ordinal) { Weight, Color, ColorDark };

    /// <summary>The tokens the toolbar sets on a node of a display: the shared ones a node takes, and the page's own.</summary>
    public static IReadOnlyList<string> ForNode { get; } = ["tone", "foreground", "background", "size", "fontSize", "font", "align", "width", "spacing"];

    /// <summary>A custom color: <c>#rgb</c> or <c>#rrggbb</c>, lowercase (as the server checks).</summary>
    public static bool IsColor(string? value) =>
        value is { Length: 4 or 7 } && value[0] == '#' && value.Skip(1).All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    /// <summary>Whether an override may set the token to the value; inside a display (<paramref name="node"/>) never <c>level</c>.</summary>
    public static bool IsOverride(string token, string value, bool node = false) =>
        !(node && token == "level")
        && (IsKnown(token, value) || (token == Weight && Weights.Contains(value)) || (token is Color or ColorDark && IsColor(value)));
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
        return new DViews(View(views.Mobile), View(views.Tablet), View(views.Desktop), View(views.Amp)) { Format = views.Format };
    }

    public static DesignViews ToApi(DViews views) => Convert<DesignViews>(views);
}
