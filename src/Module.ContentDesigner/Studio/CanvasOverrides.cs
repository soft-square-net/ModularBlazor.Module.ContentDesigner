using System.Text;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Model;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// How the canvas shows a placement's overrides (SEO rollout wave 7a), in the order the design gives: the display → its
/// device tree → the placement's overrides for the view.
/// <list type="bullet">
/// <item>A node's shared tokens (tone, size, weight, align, width, spacing) go into the display's nodes before it renders
/// (<see cref="Apply"/>), so DynamicFields writes them as the editorial pack's <c>data-mb-*</c> attributes like a
/// display's own.</item>
/// <item>Hiding a node is a small stylesheet for the view being shown (<see cref="Css"/>): a hidden node shows dimmed
/// while "show hidden" is on, like a hidden block. Weight and the theme colors (foreground, background, as the palette's
/// variables) are written there too, so the canvas shows them whatever version of the stylesheet it has.</item>
/// </list>
/// </summary>
public static class CanvasOverrides
{
    /// <summary>The display with the placement's node tokens merged into its nodes (every tree; by node id).</summary>
    public static ResolvedDisplay Apply(ResolvedDisplay display, DPlacement? placement)
    {
        var nodes = placement?.AllNodes.Where(n => n.Tokens is { Count: > 0 })
            .ToDictionary(n => n.Node, n => n.Tokens!, StringComparer.Ordinal);
        return NodeOverrides.Apply(display, nodes);
    }

    /// <summary>
    /// The stylesheet of the view's page-only overrides: weight and the theme colors on a block (its <c>data-block-id</c>)
    /// or on a node inside it (<c>data-df-id</c>), and hidden nodes.
    /// </summary>
    public static string Css(DView? design, bool showHidden)
    {
        if (design is null) return "";
        var css = new StringBuilder();
        foreach (var placement in design.AllPlacements)
        {
            var block = $".cd-canvas [data-block-id=\"{TextSaving.Escape(placement.Part)}\"]";
            // Not the element of a value edited in place, which carries the block's id too: the look is the block's.
            Look(css, block + ":not([data-cd-value])", placement.Tokens);
            foreach (var node in placement.AllNodes)
            {
                var selector = $"{block} [data-df-id=\"{TextSaving.Escape(node.Node)}\"]";
                Look(css, selector, node.Tokens);
                if (node.Hidden)
                    css.Append(selector).Append(showHidden
                        ? " { opacity: .35; outline: 1px dashed currentColor; }\n"
                        : " { display: none !important; }\n");
            }
        }
        return css.ToString();
    }

    private static void Look(StringBuilder css, string selector, IReadOnlyDictionary<string, string>? tokens)
    {
        if (tokens is null) return;
        var rules = new List<string>();
        if (tokens.GetValueOrDefault(Tokens.Weight) is { } weight && Tokens.Weights.Contains(weight))
            rules.Add($"font-weight: {(weight == "bold" ? 700 : 400)}");
        // Theme colors (typed style): the palette's variables, so they follow the dark theme. Written here too so the
        // canvas shows them whatever version of DynamicFields' renderer writes the display's attributes.
        if (tokens.GetValueOrDefault("foreground") is { } fg && Tokens.Colors.Contains(fg)) rules.Add($"color: var(--mb-color-{fg})");
        if (tokens.GetValueOrDefault("background") is { } bg && Tokens.Colors.Contains(bg)) rules.Add($"background-color: var(--mb-color-{bg})");
        if (rules.Count > 0) css.Append(selector).Append(" { ").Append(string.Join("; ", rules)).Append("; }\n");
    }
}
