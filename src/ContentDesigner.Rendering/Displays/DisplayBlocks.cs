using Microsoft.AspNetCore.Components;
using soft.square.net.DynamicFields.Rendering.Catalog;

namespace soft.square.net.ContentDesigner.Rendering.Displays;

/// <summary>
/// The served page's <see cref="BlockOverride"/>: a block that <see cref="DisplayRule"/> shows through a display is
/// drawn with <see cref="DisplayedBlock"/> from the given catalog (the display trees the page was published with);
/// every other block, and every block of the AMP page, keeps its block renderer. A display or a field the catalog does
/// not hold counts as "no display".
/// </summary>
public sealed class DisplayBlocks(IRenderCatalog catalog, string? culture)
{
    public RenderFragment? Block(BlockNode node, bool amp)
    {
        var block = node.Block;
        if (catalog.Field(block.FieldKey, block.FieldVersion) is null) return null;
        var named = node.Display;
        var choice = DisplayRule.Choose(amp, named, named is not null && Has(node, named), node.Templated,
            Has(node, DisplayRule.DefaultDisplay), DisplayRule.IsContainer(block) && TreeKnown(block));
        if (choice is not { Rendering: BlockRendering.Display, Display: { } display }) return null;
        return builder =>
        {
            builder.OpenComponent<DisplayedBlock>(0);
            builder.AddComponentParameter(1, nameof(DisplayedBlock.Block), block);
            builder.AddComponentParameter(2, nameof(DisplayedBlock.Content), DisplayRule.ToContent(block));
            builder.AddComponentParameter(3, nameof(DisplayedBlock.Catalog), catalog);
            builder.AddComponentParameter(4, nameof(DisplayedBlock.Attributes), node.Attributes);
            builder.AddComponentParameter(5, nameof(DisplayedBlock.Display), display);
            builder.AddComponentParameter(6, nameof(DisplayedBlock.Culture), culture);
            builder.SetKey(block.Id);
            builder.CloseComponent();
        };
    }

    private bool Has(BlockNode node, string display) => catalog.Display(node.Block.FieldKey, node.Block.FieldVersion, display) is not null;

    private bool TreeKnown(Model.RenderBlock block) =>
        catalog.Field(block.FieldKey, block.FieldVersion) is not null && (block.Children ?? []).All(TreeKnown);
}
