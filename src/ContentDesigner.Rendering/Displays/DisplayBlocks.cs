using Microsoft.AspNetCore.Components;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.DynamicFields.Rendering;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Host;
using soft.square.net.DynamicFields.Rendering.Model;

namespace soft.square.net.ContentDesigner.Rendering.Displays;

/// <summary>
/// The served page's <see cref="BlockOverride"/>: a block that <see cref="DisplayRule"/> shows through a display is
/// drawn with <see cref="DisplayedBlock"/> from the given catalog (the display trees the page was published with);
/// every other block, and every block of the AMP page, keeps its block renderer. A display or a field the catalog does
/// not hold counts as "no display".
/// <para>A list of posts (<c>block.posts</c>) shows other posts, which DynamicFields does not have: it keeps its block
/// renderer, and so does a container with one inside, whose other blocks still show through their own displays.</para>
/// </summary>
public sealed class DisplayBlocks(IRenderCatalog catalog, string? culture, RenderSources? sources = null, Device device = Device.Default)
{
    private readonly PageCatalog _drawn = new(catalog);

    /// <summary>The display a block shows through, or null: its block renderer.</summary>
    public string? DisplayOf(BlockNode node, bool amp)
    {
        var block = node.Block;
        if (catalog.Field(block.FieldKey, block.FieldVersion) is null || HoldsPosts(block)) return null;
        var named = node.Display;
        var choice = DisplayRule.Choose(amp, named, named is not null && Has(node, named), node.Templated,
            Has(node, DisplayRule.DefaultDisplay), DisplayRule.IsContainer(block) && TreeKnown(block));
        return choice is { Rendering: BlockRendering.Display } ? choice.Display : null;
    }

    public RenderFragment? Block(BlockNode node, bool amp)
    {
        if (DisplayOf(node, amp) is not { } display) return null;
        var block = node.Block;
        // An image without a caption or alternative text of its own shows the ones Media had when the post was published.
        var content = DisplayRule.ToContent(block);
        if (culture is not null) content = AssetPins.Resolve(content, catalog, culture);
        IRenderCatalog shown = node.NodeOverrides.Count == 0
            ? _drawn
            : new OverrideCatalog(_drawn, block.FieldKey, block.FieldVersion, display, d => d is null ? null : NodeOverrides.Apply(d, node.NodeOverrides));
        return builder =>
        {
            builder.OpenComponent<DisplayedBlock>(0);
            builder.AddComponentParameter(1, nameof(DisplayedBlock.Block), block);
            builder.AddComponentParameter(2, nameof(DisplayedBlock.Content), content);
            builder.AddComponentParameter(3, nameof(DisplayedBlock.Catalog), shown);
            builder.AddComponentParameter(4, nameof(DisplayedBlock.Attributes), node.Attributes);
            builder.AddComponentParameter(5, nameof(DisplayedBlock.Display), display);
            builder.AddComponentParameter(6, nameof(DisplayedBlock.Culture), culture);
            builder.AddComponentParameter(7, nameof(DisplayedBlock.Device), device);
            builder.AddComponentParameter(8, nameof(DisplayedBlock.Sources), sources);
            builder.SetKey(block.Id);
            builder.CloseComponent();
        };
    }

    private bool Has(BlockNode node, string display) => catalog.Display(node.Block.FieldKey, node.Block.FieldVersion, display) is not null;

    private bool TreeKnown(RenderBlock block) =>
        catalog.Field(block.FieldKey, block.FieldVersion) is not null && (block.Children ?? []).All(TreeKnown);

    private static bool HoldsPosts(RenderBlock block) =>
        block.FieldKey == PostListText.FieldKey || (block.Children ?? []).Any(HoldsPosts);
}
