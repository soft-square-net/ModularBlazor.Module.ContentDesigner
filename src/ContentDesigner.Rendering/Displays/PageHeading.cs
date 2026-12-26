using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using soft.square.net.ContentDesigner.Rendering.Blocks;
using soft.square.net.ContentDesigner.Rendering.Displays;
using soft.square.net.DynamicFields.Rendering;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.DynamicFields.Rendering.Nodes;
using soft.square.net.DynamicFields.Rendering.Starters;

[assembly: DisplayNode(PageHeading.Kind, typeof(PageHeading), Accepts = [PropertyKind.Text], Title = "Heading")]

namespace soft.square.net.ContentDesigner.Rendering.Displays;

/// <summary>
/// A heading of a display on a served page. DynamicFields takes a heading's level from where the content sits, and in a
/// post's body, drawn as a part of a page, that is one too low: <c>h1</c>, then <c>h3</c>. A designed page keeps the
/// levels its block renderers write: a heading, a section or a factbox has its <c>level</c> token, else <c>h2</c>, and a
/// heading of theirs that is not the content's title is one below. The title of any other block (a video, a gallery) is
/// no heading there but a caption; here it is an <c>h3</c>, as on the canvas, so it never outranks the part it is in.
/// <see cref="PageCatalog"/> puts it in the trees; no stored display names this kind.
/// </summary>
public sealed class PageHeading : ComponentBase
{
    public const string Kind = "cd.heading";

    [Parameter] public DisplayNodeContext Context { get; set; } = default!;

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        if (Context.Property is not { } property) return;
        var text = string.Join(", ", BlockContext.ValueTexts(Context.Content.Content, property.Key).Where(t => !string.IsNullOrWhiteSpace(t)));
        if (text.Length == 0) return;
        var style = new TokenMap();
        style.SetStyle(Context.Content.Style);
        int? own = style.Get("level", TokenMap.Base) is ['h', >= '1' and <= '6' and var at] ? at - '0'
            : Context.Field.Key is "block.heading" or SectionBlock.FieldKey or "block.factbox" ? 2 : null;
        var level = own is not { } its ? 3 : SeoRoles.TitleOf(Context.Field)?.Key == property.Key ? its : Math.Min(its + 1, 6);

        builder.OpenElement(0, "h" + level.ToString(CultureInfo.InvariantCulture));
        builder.AddAttribute(1, "data-df-property", property.Key);
        builder.AddAttribute(2, "data-df-node", NodeKinds.Value);
        if (Context.Node.Id is { Length: > 0 } id) builder.AddAttribute(3, "data-df-id", id);
        // The look of its level, unless the display's level token gives it another size (which never sets the element):
        // the editorial stylesheet's data-mb-level, as on a block renderer's heading. It has no rule for the
        // data-mb-heading-size DynamicFields writes, and MudTail's base styles leave a bare heading at the text's size.
        var look = new TokenMap();
        look.Set("level", TokenMap.Base, "h" + level.ToString(CultureInfo.InvariantCulture));
        if (Context.Node.Tokens is { Count: > 0 } tokens) look.SetStyle(JsonSerializer.SerializeToElement(tokens));
        builder.AddMultipleAttributes(4, look.Attributes());
        // The value's classes, as DynamicFields writes them on every other value: post-news-headline, then the custom ones.
        builder.AddAttribute(5, "class", Context.Field.Classes(property));
        builder.AddContent(6, text);
        builder.CloseElement();
    }
}

/// <summary>
/// The displays of a catalog as a served page draws them: DynamicFields' starter where the tenant has none of a key (the
/// renderer would take it itself), and every heading a <see cref="PageHeading"/>. For drawing only; which way a block
/// shows is decided from the catalog itself, where a starter is no display of the tenant's.
/// </summary>
internal sealed class PageCatalog(IRenderCatalog inner) : IRenderCatalog
{
    private readonly ConcurrentDictionary<(string, int, string), ResolvedDisplay?> _displays = new();

    public RenderField? Field(string key, int version) => inner.Field(key, version);

    public ResolvedDisplay? Display(string field, int version, string display) =>
        _displays.GetOrAdd((field, version, display), _ =>
        {
            if (inner.Field(field, version) is not { } of) return inner.Display(field, version, display);
            if ((inner.Display(field, version, display) ?? StarterDisplays.For(of, display)) is not { } found) return null;
            DisplayNode? Map(DisplayNode? node) => node is null ? null : node with
            {
                Kind = node is { Kind: NodeKinds.Value, As: "heading" } && of.Property(node.Property) is { Kind: PropertyKind.Text } ? PageHeading.Kind : node.Kind,
                Nodes = node.Nodes is { } nodes ? [.. nodes.Select(n => Map(n)!)] : null
            };
            var t = found.Trees;
            return found with { Trees = new DisplayTrees(Map(t.Default)!, Map(t.Mobile), Map(t.Tablet), Map(t.Desktop), t.Amp) };
        });
}
