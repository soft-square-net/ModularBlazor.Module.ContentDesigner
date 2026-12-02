using System.Text.Json;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Model;
using CdBlock = soft.square.net.ContentDesigner.Rendering.Model.RenderBlock;
using CdDocument = soft.square.net.ContentDesigner.Rendering.Model.RenderDocument;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>How the canvas shows one block.</summary>
public enum BlockRendering
{
    /// <summary>ContentDesigner's block renderer for its field (or the fallback list of values).</summary>
    Renderer,

    /// <summary>ContentDesigner's block renderer, shaped by the block template its placement names.</summary>
    Template,

    /// <summary>DynamicFields' <c>&lt;FieldDisplay&gt;</c> with the field's <c>default</c> display.</summary>
    Display
}

/// <summary>
/// Which way the canvas shows a block (SEO rollout wave 4b, the step before displays replace block templates, D2):
/// <list type="number">
///   <item>a block template the placement names (in any web view) keeps the block as the author shaped it;</item>
///   <item>otherwise the field's own <c>default</c> display, when the tenant has one;</item>
///   <item>otherwise ContentDesigner's block renderer, as before.</item>
/// </list>
/// The AMP view keeps ContentDesigner's AMP renderers.
/// </summary>
public static class BlockDisplayChoice
{
    /// <summary>The display key the canvas uses.</summary>
    public const string DefaultDisplay = "default";

    public static BlockRendering Choose(bool amp, bool hasTemplate, bool hasDefaultDisplay) =>
        hasTemplate ? BlockRendering.Template
        : !amp && hasDefaultDisplay ? BlockRendering.Display
        : BlockRendering.Renderer;

    /// <summary>The contents (their ids, without "content:") whose placement names a block template in a web view.</summary>
    public static IReadOnlySet<string> Templated(DViews? views)
    {
        var templated = new HashSet<string>(StringComparer.Ordinal);
        if (views is null) return templated;
        foreach (var view in Views.Web)
            foreach (var placement in DesignEditor.Resolve(views, view).AllPlacements)
                if (placement.BlockTemplateId is not null && DesignEditor.IsContent(placement.Part))
                    templated.Add(placement.Part["content:".Length..]);
        return templated;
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
    public static RenderContent ToContent(CdBlock block) =>
        new(block.FieldKey, block.FieldVersion, block.Content,
            block.Style.ValueKind == JsonValueKind.Undefined ? default : block.Style,
            block.Children is { Count: > 0 } children ? [.. children.Select(ToContent)] : null,
            block.NodeId);
}

/// <summary>
/// The fields and <c>default</c> displays of the post's blocks, loaded once per field version from DynamicFields (through
/// the given source) into one catalog the canvas's <c>&lt;FieldDisplay&gt;</c> components share. What can't be loaded
/// (DynamicFields down, no right to read it) counts as "no display": the block shows as before.
/// </summary>
public sealed class StudioDisplays(IRenderCatalogSource source)
{
    private readonly RenderCatalogLoader _loader = new(source);
    private readonly HashSet<(string Field, int Version)> _asked = [];

    public RenderCatalog Catalog { get; } = new();

    /// <summary>Raised when a load found something new to show.</summary>
    public event Action? Changed;

    /// <summary>Whether the block's field (at its version) has a <c>default</c> display, as far as loaded.</summary>
    public bool HasDefault(CdBlock block) =>
        Catalog.Display(block.FieldKey, block.FieldVersion, BlockDisplayChoice.DefaultDisplay) is not null;

    /// <summary>Loads what the document's blocks need that is not loaded yet; true when a block got a display.</summary>
    public async Task<bool> LoadAsync(CdDocument document, CancellationToken ct = default)
    {
        var found = false;
        foreach (var block in document.Contents)
        {
            if (!_asked.Add((block.FieldKey, block.FieldVersion))) continue;
            try
            {
                await _loader.LoadAsync(BlockDisplayChoice.ToContent(block), BlockDisplayChoice.DefaultDisplay, Device.Default, ct, Catalog);
                found |= HasDefault(block);
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException)
            {
                // No display then: the block renderer shows it. Asked again when the studio opens anew.
            }
        }
        if (found) Changed?.Invoke();
        return found;
    }

    /// <summary>How the canvas shows a block now.</summary>
    public BlockRendering Choose(CdBlock block, bool amp, IReadOnlySet<string> templated) =>
        BlockDisplayChoice.Choose(amp, templated.Contains(block.Id), HasDefault(block));
}
