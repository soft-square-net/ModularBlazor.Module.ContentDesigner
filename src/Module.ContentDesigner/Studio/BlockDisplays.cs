using System.Text.Json;
using System.Text.RegularExpressions;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.DynamicFields.Rendering.Starters;
using CdBlock = soft.square.net.ContentDesigner.Rendering.Model.RenderBlock;
using CdDocument = soft.square.net.ContentDesigner.Rendering.Model.RenderDocument;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>How the canvas shows one block.</summary>
public enum BlockRendering
{
    /// <summary>ContentDesigner's block renderer for its field (a custom renderer), or its fallback list of values (the starter layout).</summary>
    Renderer,

    /// <summary>ContentDesigner's block renderer, shaped by a block template its placement still names (not migrated yet).</summary>
    Template,

    /// <summary>DynamicFields' <c>&lt;FieldDisplay&gt;</c> with a display of the field (<see cref="BlockChoice.Display"/>).</summary>
    Display
}

/// <summary>How a block shows, and through which display when it shows through one.</summary>
public readonly record struct BlockChoice(BlockRendering Rendering, string? Display = null);

/// <summary>
/// Which way the canvas shows a block (Displays D2, SEO rollout wave 6b: displays replace block templates):
/// <list type="number">
///   <item>the display its placement names, when the field has it (a draft counts: the studio shows drafts);</item>
///   <item>a block template its placement still names (one the migration has not taken yet);</item>
///   <item>the field's own <c>default</c> display, when the tenant has one;</item>
///   <item>a container of the body tree (<c>block.body</c>, <c>block.section</c>, any block with children): its field's
///   <c>default</c> display all the same, which DynamicFields fills from its starter display or starter layout, once
///   the fields of the blocks inside it are loaded (<see cref="StudioDisplays.TreeLoaded"/>; its renderer until then);</item>
///   <item>otherwise ContentDesigner's block renderer for the field (a custom renderer), else its fallback, the starter layout.</item>
/// </list>
/// The AMP view keeps ContentDesigner's AMP renderers.
/// </summary>
public static partial class BlockDisplayChoice
{
    /// <summary>The display key the canvas uses when a placement names none.</summary>
    public const string DefaultDisplay = "default";

    [GeneratedRegex("^[a-z][a-z0-9]*(?:-[a-z0-9]+)*$")]
    private static partial Regex KeyPattern();

    /// <summary>A display key: lowercase words joined by '-' (DynamicFields' rule).</summary>
    public static bool IsKey(string? key) => key is { Length: > 0 and <= 64 } && KeyPattern().IsMatch(key);

    /// <summary>Whether the block holds part of the body tree (its children render through its display).</summary>
    public static bool IsContainer(CdBlock block) =>
        block.FieldKey is "block.body" or "block.section" || block.Children is { Count: > 0 };

    public static BlockChoice Choose(bool amp, string? placementDisplay, bool hasPlacementDisplay, bool hasTemplate, bool hasDefaultDisplay,
        bool container = false)
    {
        if (!amp && placementDisplay is not null && hasPlacementDisplay) return new(BlockRendering.Display, placementDisplay);
        if (hasTemplate) return new(BlockRendering.Template);
        if (!amp && (hasDefaultDisplay || container)) return new(BlockRendering.Display, DefaultDisplay);
        return new(BlockRendering.Renderer);
    }

    /// <summary>
    /// The contents (their ids, without "content:") whose placement still names a block template, and no display, in a
    /// web view: the canvas shapes those with the template (the migration has not taken it yet).
    /// </summary>
    public static IReadOnlySet<string> Templated(DViews? views)
    {
        var templated = new HashSet<string>(StringComparer.Ordinal);
        if (views is null) return templated;
        foreach (var view in Views.Web)
            foreach (var placement in DesignEditor.Resolve(views, view).AllPlacements)
                if (placement.BlockTemplateId is not null && placement.Display is null && DesignEditor.IsContent(placement.Part))
                    templated.Add(placement.Part["content:".Length..]);
        return templated;
    }

    /// <summary>The display keys placements name, by content id (without "content:"), in every view.</summary>
    public static IReadOnlyDictionary<string, IReadOnlySet<string>> Named(DViews? views)
    {
        var named = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        if (views is not null)
            foreach (var view in Views.All)
                foreach (var placement in DesignEditor.Resolve(views, view).AllPlacements)
                    if (placement.Display is { } display && DesignEditor.IsContent(placement.Part))
                    {
                        var id = placement.Part["content:".Length..];
                        if (!named.TryGetValue(id, out var keys)) named[id] = keys = new HashSet<string>(StringComparer.Ordinal);
                        keys.Add(display);
                    }
        return named.ToDictionary(n => n.Key, n => (IReadOnlySet<string>)n.Value, StringComparer.Ordinal);
    }

    /// <summary>The display tree a studio view shows (the AMP view keeps ContentDesigner's renderers).</summary>
    public static Device DeviceOf(string view) => view switch
    {
        Views.Mobile => Device.Mobile,
        Views.Tablet => Device.Tablet,
        Views.Desktop => Device.Desktop,
        _ => Device.Default
    };

    /// <summary>A content of the post as DynamicFields' renderer takes it (its values already in the shown language).</summary>
    public static RenderContent ToContent(CdBlock block) => ToContent(block, nested: false);

    private static RenderContent ToContent(CdBlock block, bool nested) =>
        new(block.FieldKey, block.FieldVersion, block.Content,
            nested && NestedBlocks.IsContent(block) ? NestedBlocks.Marked(block.Style, block.NodeId)
                : block.Style.ValueKind == JsonValueKind.Undefined ? default : block.Style,
            block.Children is { Count: > 0 } children ? [.. children.Select(c => ToContent(c, nested: true))] : null,
            block.NodeId);
}

/// <summary>
/// The fields and displays of the post's blocks (their <c>default</c> display and every display a placement names),
/// loaded once per field version and key from DynamicFields (through the given source) into one catalog the canvas's
/// <c>&lt;FieldDisplay&gt;</c> components share. The studio asks for the display <b>drafts</b>, so a design change shows
/// before it is published; a user DynamicFields refuses drafts to (no <c>dynamicfields.displays</c>) gets the published
/// displays instead. What can't be loaded (DynamicFields down, no right to read it) counts as "no display": the block
/// shows as before.
/// </summary>
public sealed class StudioDisplays(IRenderCatalogSource source)
{
    private readonly RenderCatalogLoader _drafts = new(source) { Drafts = true };
    private readonly RenderCatalogLoader _published = new(source);
    private readonly HashSet<(string Field, int Version, string Display)> _asked = [];

    /// <summary>The field versions a load was started for (a block's own and those of the blocks inside it).</summary>
    private readonly HashSet<(string Field, int Version)> _fieldsAsked = [];

    /// <summary>The field versions whose load ended (found or not): a container waits for its whole tree's.</summary>
    private readonly HashSet<(string Field, int Version)> _fieldsDone = [];

    public RenderCatalog Catalog { get; } = new();

    /// <summary>Whether the catalog holds display drafts (false once DynamicFields refused them to this user).</summary>
    public bool Drafts { get; private set; } = true;

    /// <summary>Raised when a load found something new to show.</summary>
    public event Action? Changed;

    /// <summary>Whether the block's field (at its version) has the display, as far as loaded.</summary>
    public bool Has(CdBlock block, string display) => Catalog.Display(block.FieldKey, block.FieldVersion, display) is not null;

    /// <summary>Whether the block's field (at its version) has a <c>default</c> display, as far as loaded.</summary>
    public bool HasDefault(CdBlock block) => Has(block, BlockDisplayChoice.DefaultDisplay);

    /// <summary>
    /// Loads what the document's blocks need that is not loaded yet: each block's <c>default</c> display and the displays
    /// its placements name (<paramref name="named"/>, by content id); true when a block got a display.
    /// A block whose tree holds a field version not asked yet (an embed, a factbox or a correction put in the body) is
    /// loaded again, so the fields of the blocks inside it are in the catalog. <see cref="Changed"/> is raised whenever a
    /// load ran, not only when a block got a display of its own: a body shown through its starter display needs the canvas
    /// to render again once its children's fields are in the catalog (bug B: else they show as DynamicFields' placeholder).
    /// </summary>
    public async Task<bool> LoadAsync(CdDocument document, IReadOnlyDictionary<string, IReadOnlySet<string>>? named = null, CancellationToken ct = default)
    {
        var found = false;
        var loaded = false;
        foreach (var block in document.Contents)
        {
            var tree = FieldsOf(block).ToList();
            var fresh = tree.Where(f => _fieldsAsked.Add(f)).ToList();
            var keys = new List<string> { BlockDisplayChoice.DefaultDisplay };
            if (named?.GetValueOrDefault(block.Id) is { } more) keys.AddRange(more.Where(k => k != BlockDisplayChoice.DefaultDisplay));
            foreach (var key in keys)
            {
                var newKey = _asked.Add((block.FieldKey, block.FieldVersion, key));
                if (!newKey && !(fresh.Count > 0 && key == BlockDisplayChoice.DefaultDisplay)) continue;
                try
                {
                    await LoadOneAsync(block, key, ct);
                    found |= newKey && Has(block, key);
                }
                catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException)
                {
                    // No display then: the block shows as before. Asked again when the studio opens anew.
                }
                finally
                {
                    loaded = true; // even a load that failed half way may have put fields in the catalog
                }
            }
            _fieldsDone.UnionWith(fresh);
        }
        // A content inside another (a paragraph in the body) is not in Contents: load the displays asked for it by id
        // (its placement's, the Templates pane's cards and ghost). Without this its cards stayed "Loading…" (L4).
        foreach (var (id, more) in named ?? new Dictionary<string, IReadOnlySet<string>>())
        {
            if (document.Contents.Any(b => b.Id == id) || StudioThumbs.Block(document, id) is not { } nested) continue;
            foreach (var key in more)
            {
                if (!_asked.Add((nested.FieldKey, nested.FieldVersion, key))) continue;
                try
                {
                    await LoadOneAsync(nested, key, ct);
                    found |= Has(nested, key);
                }
                catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException)
                {
                    // No display then, as above.
                }
                finally
                {
                    loaded = true;
                }
            }
        }
        if (loaded) Changed?.Invoke();
        return found;
    }

    /// <summary>The field versions of a block and of the blocks inside it (as deep as DynamicFields' loader walks).</summary>
    private static IEnumerable<(string Field, int Version)> FieldsOf(CdBlock block, int depth = 1)
    {
        yield return (block.FieldKey, block.FieldVersion);
        if (depth >= 12) yield break;
        foreach (var child in block.Children ?? [])
            foreach (var field in FieldsOf(child, depth + 1))
                yield return field;
    }

    /// <summary>
    /// Whether the loads of the block's field version and those of every block inside it have ended. Until then a
    /// container shows through its renderer, not through its display: DynamicFields' display would show a child whose
    /// field isn't in the catalog yet as a placeholder (‹block.embed 1›).
    /// </summary>
    public bool TreeLoaded(CdBlock block) => FieldsOf(block).All(_fieldsDone.Contains);

    private async Task LoadOneAsync(CdBlock block, string key, CancellationToken ct)
    {
        if (Drafts)
        {
            try
            {
                await _drafts.LoadAsync(BlockDisplayChoice.ToContent(block), key, Device.Default, ct, Catalog);
                return;
            }
            catch (HttpRequestException e) when (e.StatusCode is System.Net.HttpStatusCode.Forbidden)
            {
                Drafts = false; // DynamicFields shows drafts only to who may edit displays: the published ones, then.
            }
        }
        await _published.LoadAsync(BlockDisplayChoice.ToContent(block), key, Device.Default, ct, Catalog);
    }

    /// <summary>
    /// What a block shows through a display key: the tenant's display (its draft first), else the library's starter
    /// display of that key, else (for <c>default</c>) the field's starter layout as a display; null when the field isn't loaded.
    /// </summary>
    public ResolvedDisplay? Shown(CdBlock block, string key)
    {
        if (Catalog.Display(block.FieldKey, block.FieldVersion, key) is { } display) return display;
        if (Catalog.Field(block.FieldKey, block.FieldVersion) is not { } field) return null;
        if (StarterDisplays.For(field, key) is { } starter) return starter;
        return key == BlockDisplayChoice.DefaultDisplay
            ? new ResolvedDisplay(key, 0, new Dictionary<string, string> { ["en"] = "Default" }, null, new DisplayTrees(StarterDisplays.Layout(field)), Starter: true)
            : null;
    }

    /// <summary>
    /// Loads one display of a field again (its draft was saved here), for every block of that field the document holds,
    /// and tells the canvas.
    /// </summary>
    public async Task ReloadAsync(CdDocument document, string field, string key, CancellationToken ct = default)
    {
        var changed = false;
        foreach (var version in document.Contents.Where(b => b.FieldKey == field).Select(b => b.FieldVersion).Distinct())
        {
            var block = document.Contents.First(b => b.FieldKey == field && b.FieldVersion == version);
            var fresh = new RenderCatalog();
            try
            {
                await (Drafts ? _drafts : _published).LoadAsync(BlockDisplayChoice.ToContent(block) with { Children = null }, key, Device.Default, ct, fresh);
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException)
            {
                continue; // the canvas keeps what it showed
            }
            Catalog.Add(field, version, key, fresh.Display(field, version, key));
            _asked.Add((field, version, key));
            changed = true;
        }
        if (changed) Changed?.Invoke();
    }

    /// <summary>How the canvas shows a block now, given the display its placement names (null: none).</summary>
    public BlockChoice Choose(CdBlock block, bool amp, string? placementDisplay, IReadOnlySet<string> templated) =>
        BlockDisplayChoice.Choose(amp, placementDisplay, placementDisplay is not null && Has(block, placementDisplay),
            templated.Contains(block.Id), HasDefault(block), BlockDisplayChoice.IsContainer(block) && TreeLoaded(block));
}
