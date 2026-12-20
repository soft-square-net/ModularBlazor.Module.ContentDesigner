using System.Text.Json;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.DynamicFields.Rendering.Model;

namespace soft.square.net.ContentDesigner.Rendering.Displays;

/// <summary>How a block shows.</summary>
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
/// Which way a block shows, the same on the studio canvas and on a served page (Displays D2, SEO rollout wave 6b:
/// displays replace block templates):
/// <list type="number">
///   <item>the display its placement names, when the field has it;</item>
///   <item>a block template its placement still names (one the migration has not taken yet);</item>
///   <item>the field's own <c>default</c> display, when the tenant has one;</item>
///   <item>a container of the body tree (<c>block.body</c>, <c>block.section</c>, any block with children): its field's
///   <c>default</c> display all the same, which DynamicFields fills from its starter display or starter layout, once
///   the fields of the blocks inside it are known;</item>
///   <item>otherwise ContentDesigner's block renderer for the field (a custom renderer), else its fallback, the starter layout.</item>
/// </list>
/// The AMP view keeps ContentDesigner's AMP renderers.
/// </summary>
public static class DisplayRule
{
    /// <summary>The display key used when a placement names none.</summary>
    public const string DefaultDisplay = "default";

    /// <summary>Whether the block holds part of the body tree (its children render through its display).</summary>
    public static bool IsContainer(RenderBlock block) =>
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
    /// A content of the post as DynamicFields' renderer takes it (its values already in the shown language).
    /// <paramref name="childStyle"/> may change the style of a block inside another (the studio marks it for selection).
    /// </summary>
    public static RenderContent ToContent(RenderBlock block, Func<RenderBlock, JsonElement?>? childStyle = null) =>
        ToContent(block, childStyle, nested: false);

    private static RenderContent ToContent(RenderBlock block, Func<RenderBlock, JsonElement?>? childStyle, bool nested) =>
        new(block.FieldKey, block.FieldVersion, block.Content,
            (nested ? childStyle?.Invoke(block) : null) ?? (block.Style.ValueKind == JsonValueKind.Undefined ? default : block.Style),
            block.Children is { Count: > 0 } children ? [.. children.Select(c => ToContent(c, childStyle, nested: true))] : null,
            block.NodeId);
}
