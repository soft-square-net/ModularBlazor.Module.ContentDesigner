using System.Globalization;
using System.Text.Json;
using soft.square.net.ContentDesigner.Rendering.Model;

namespace soft.square.net.ContentDesigner.Rendering;

/// <summary>
/// What a block renderer gets: the block's values and children, its token attributes, the inner parts the views hide
/// and their order, the culture, and whether it renders for AMP. Renderers read values through it, never the JSON.
/// </summary>
public sealed class BlockContext
{
    private readonly BlockNode _node;

    public BlockContext(BlockNode node, RenderDocument document, RenderSettings settings, bool amp,
        PageModel? page = null, BlockRendererRegistry? registry = null, BlockOverride? @override = null)
    {
        _node = node;
        Document = document;
        Settings = settings;
        Amp = amp;
        Page = page ?? new PageModel(document, [], amp);
        Registry = registry ?? BlockRendererRegistry.Default;
        Override = @override;
    }

    /// <summary>The page the block is on: a container renders its children through it (<see cref="ChildNodes"/>).</summary>
    public PageModel Page { get; }

    /// <summary>The renderers the page uses, for a container's children.</summary>
    public BlockRendererRegistry Registry { get; }

    /// <summary>The host's own view of a block (the studio's), tried first for a container's children too.</summary>
    public BlockOverride? Override { get; }

    public RenderBlock Block => _node.Block;
    public RenderDocument Document { get; }
    public RenderSettings Settings { get; }
    public bool Amp { get; }
    public CultureInfo Culture => CultureOf(Document.Culture);

    /// <summary>The block element's attributes: data-mb-* tokens and data-mb-block.</summary>
    public IReadOnlyDictionary<string, object> Attributes => _node.Attributes;

    /// <summary>The attributes split in two: those of the named tokens (for an inner element) and the rest.</summary>
    public (Dictionary<string, object> Inner, Dictionary<string, object> Outer) Split(params string[] tokens)
    {
        var inner = new Dictionary<string, object>(StringComparer.Ordinal);
        var outer = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var (name, value) in _node.Attributes)
            (tokens.Any(t => name == $"data-mb-{t}" || name.StartsWith($"data-mb-{t}-", StringComparison.Ordinal)) ? inner : outer)[name] = value;
        return (inner, outer);
    }

    /// <summary>The base value of a token on this block (<c>level</c>: h2).</summary>
    public string? Token(string token) => _node.Attributes.TryGetValue($"data-mb-{token}", out var value) ? value as string : null;

    /// <summary>Whether a value shows: it has one, and no view hides it everywhere.</summary>
    public bool Shows(string key) => !_node.HiddenEverywhere.Contains(key) && Texts(key).Count > 0;

    /// <summary>The attributes of an inner part (the views that hide it), or none.</summary>
    public IReadOnlyDictionary<string, object> Part(string key) =>
        _node.PartAttributes.TryGetValue(key, out var attributes) ? attributes : Empty;

    /// <summary>
    /// The block element's attributes for a block that is one value's element (a heading, a line of text, a paragraph,
    /// a quote's figure): <see cref="Attributes"/> with that value's part (<see cref="Part"/>: a node override's tokens,
    /// and the views that hide it) laid over them. A part's token wins over the block's; hidden is either's, per
    /// breakpoint. Without a part, <see cref="Attributes"/> as they are.
    /// </summary>
    public IReadOnlyDictionary<string, object> WithPart(string key)
    {
        var part = Part(key);
        if (part.Count == 0) return _node.Attributes;
        var merged = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var (name, value) in _node.Attributes) if (!IsHidden(name)) merged[name] = value;
        foreach (var (name, value) in part) if (!IsHidden(name)) merged[name] = value;
        // Hidden where the block or the value is hidden: each breakpoint's value in force, then only where it changes.
        string? current = null;
        for (var bp = 0; bp < TokenMap.Breakpoints.Count; bp++)
        {
            var hidden = InForce(_node.Attributes, bp) || InForce(part, bp) ? "true" : "false";
            if (hidden == (current ?? "false") && (bp > 0 || hidden == "false")) { current ??= hidden; continue; }
            merged[bp == TokenMap.Base ? "data-mb-hidden" : $"data-mb-hidden-{TokenMap.Breakpoints[bp]}"] = hidden;
            current = hidden;
        }
        return merged;
    }

    private static bool IsHidden(string attribute) => attribute == "data-mb-hidden" || attribute.StartsWith("data-mb-hidden-", StringComparison.Ordinal);

    private static bool InForce(IReadOnlyDictionary<string, object> attributes, int breakpoint)
    {
        string? value = null;
        for (var bp = 0; bp <= breakpoint; bp++)
            if (attributes.TryGetValue(bp == TokenMap.Base ? "data-mb-hidden" : $"data-mb-hidden-{TokenMap.Breakpoints[bp]}", out var at)) value = at as string;
        return value == "true";
    }

    /// <summary>The keys in the block template's order (the ones it names first), the shown ones only.</summary>
    public IEnumerable<string> Ordered(params string[] keys) =>
        keys.Select((k, i) => (k, rank: _node.PartOrder.IndexOf(k) is var at and >= 0 ? at : _node.PartOrder.Count + i))
            .OrderBy(x => x.rank).Select(x => x.k).Where(Shows);

    public string? Text(string key) => Texts(key) is { Count: > 0 } texts ? texts[0] : null;

    public IReadOnlyList<string> Texts(string key) => ValueTexts(Block.Content, key);

    public RenderAsset? Asset(string key) => Text(key) is { } id ? Settings.Asset(id, Document.Assets) : null;

    /// <summary>Every value of the block as the page shows it, in the content's order (for the fallback).</summary>
    public IEnumerable<(string Key, string Text)> AllValues()
    {
        if (Block.Content.ValueKind != JsonValueKind.Object) yield break;
        foreach (var entry in Block.Content.EnumerateObject())
            if (!_node.HiddenEverywhere.Contains(entry.Name))
                foreach (var text in ValueTexts(Block.Content, entry.Name, Document.Culture))
                    yield return (entry.Name, text);
    }

    /// <summary>The children (a gallery's images), each with its own style and no placement.</summary>
    public IEnumerable<BlockContext> Children() =>
        ChildNodes().Select(child => new BlockContext(child, Document, Settings, Amp, Page, Registry, Override));

    /// <summary>
    /// The children as page nodes, each with its own style and no placement, in reading order: what a container (a post's
    /// <c>block.body</c>, a <c>block.section</c>) renders through the page's renderers (<see cref="NodeView"/>).
    /// </summary>
    public IEnumerable<BlockNode> ChildNodes() =>
        (Block.Children ?? []).Select(child =>
        {
            var map = new TokenMap();
            map.SetStyle(child.Style, baseOnly: Amp);
            var attributes = map.Attributes();
            attributes["data-mb-block"] = child.FieldKey;
            return new BlockNode(child, attributes, [], new Dictionary<string, IReadOnlyDictionary<string, object>>(), new HashSet<string>());
        });

    /// <summary>
    /// A value's texts: a list's items, or the value alone. With the page's <paramref name="culture"/> they are what a
    /// reader gets, a yes-or-no value answered in that language (<see cref="YesNo"/>); without it, what code reads
    /// (<c>true</c>, <c>false</c>).
    /// </summary>
    internal static IReadOnlyList<string> ValueTexts(JsonElement content, string key, string? culture = null)
    {
        if (content.ValueKind != JsonValueKind.Object || !content.TryGetProperty(key, out var value)) return [];
        return value.ValueKind == JsonValueKind.Array
            ? [.. value.EnumerateArray().Select(item => Scalar(item, culture)).OfType<string>()]
            : Scalar(value, culture) is { } text ? [text] : [];
    }

    private static string? Scalar(JsonElement value, string? culture) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() is { Length: > 0 } s ? s : null,
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True or JsonValueKind.False when culture is not null => YesNo.Of(value.GetBoolean(), culture),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Object when value.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String => id.GetString(),
        _ => null
    };

    internal static CultureInfo CultureOf(string culture)
    {
        try { return CultureInfo.GetCultureInfo(culture); }
        catch (CultureNotFoundException) { return CultureInfo.InvariantCulture; }
    }

    private static readonly IReadOnlyDictionary<string, object> Empty = new Dictionary<string, object>();
}

internal static class ListExtensions
{
    public static int IndexOf(this IReadOnlyList<string> list, string value)
    {
        for (var i = 0; i < list.Count; i++) if (list[i] == value) return i;
        return -1;
    }
}
