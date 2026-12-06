using System.Text;
using System.Text.Json;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Model;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// How the canvas shows a placement's overrides (SEO rollout wave 7a), in the order the design gives: the display → its
/// device tree → the placement's overrides for the view.
/// <list type="bullet">
/// <item>A node's shared tokens (tone, size, align, width, spacing) go into the display's nodes before it renders
/// (<see cref="Apply"/>), so DynamicFields writes them as the editorial pack's <c>data-mb-*</c> attributes like a
/// display's own.</item>
/// <item>What the pack has no attribute for (weight, custom colors) and hiding a node are a small stylesheet for the
/// view being shown (<see cref="Css"/>): a hidden node shows dimmed while "show hidden" is on, like a hidden block. Theme
/// colors (foreground, background) are written there too, as the palette's variables.</item>
/// </list>
/// </summary>
public static class CanvasOverrides
{
    /// <summary>The display with the placement's node tokens merged into its nodes (every tree; by node id).</summary>
    public static ResolvedDisplay Apply(ResolvedDisplay display, DPlacement? placement)
    {
        var nodes = placement?.AllNodes.Where(n => n.Tokens is { Count: > 0 })
            .ToDictionary(n => n.Node, n => n.Tokens!.Where(t => !Tokens.PageOnly.Contains(t.Key)).ToList(), StringComparer.Ordinal);
        if (nodes is null || nodes.Values.All(t => t.Count == 0)) return display;
        DisplayNode? Map(DisplayNode? node)
        {
            if (node is null) return null;
            var changed = node with { Nodes = node.Nodes is { } children ? [.. children.Select(c => Map(c)!)] : null };
            if (node.Id is not { } id || !nodes.TryGetValue(id, out var tokens) || tokens.Count == 0) return changed;
            var merged = new Dictionary<string, JsonElement>(node.Tokens ?? new Dictionary<string, JsonElement>(), StringComparer.Ordinal);
            foreach (var (token, value) in tokens) merged[token] = JsonSerializer.SerializeToElement(value);
            return changed with { Tokens = merged };
        }
        var trees = display.Trees;
        return display with
        {
            Trees = new DisplayTrees(Map(trees.Default)!, Map(trees.Mobile), Map(trees.Tablet), Map(trees.Desktop), Map(trees.Amp))
        };
    }

    /// <summary>
    /// The stylesheet of the view's page-only overrides: weight and custom color on a block (its <c>data-block-id</c>) or
    /// on a node inside it (<c>data-df-id</c>), the dark-mode color under <c>[data-theme="dark"]</c>, and hidden nodes.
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
        if (tokens.GetValueOrDefault(Tokens.Color) is { } color && Tokens.IsColor(color)) rules.Add($"color: {color}");
        // Theme colors (typed style): the palette's variables, so they follow the dark theme. Written here too so the
        // canvas shows them whatever version of DynamicFields' renderer writes the display's attributes.
        else if (tokens.GetValueOrDefault("foreground") is { } fg && Tokens.Colors.Contains(fg)) rules.Add($"color: var(--mb-color-{fg})");
        if (tokens.GetValueOrDefault("background") is { } bg && Tokens.Colors.Contains(bg)) rules.Add($"background-color: var(--mb-color-{bg})");
        if (rules.Count > 0) css.Append(selector).Append(" { ").Append(string.Join("; ", rules)).Append("; }\n");
        if (tokens.GetValueOrDefault(Tokens.ColorDark) is { } dark && Tokens.IsColor(dark))
            css.Append("[data-theme=\"dark\"] ").Append(selector).Append(" { color: ").Append(dark).Append("; }\n");
    }
}

/// <summary>
/// A render catalog that answers one display (a field version and key) from a function of the real one: the
/// placement's node overrides, or the display being edited in the studio. Everything else is the inner catalog's.
/// </summary>
public sealed class OverrideCatalog(IRenderCatalog inner, string field, int version, string display, Func<ResolvedDisplay?, ResolvedDisplay?> map) : IRenderCatalog
{
    private ResolvedDisplay? _from;
    private ResolvedDisplay? _mapped;
    private bool _done;

    public RenderField? Field(string key, int fieldVersion) => inner.Field(key, fieldVersion);

    public ResolvedDisplay? Display(string fieldKey, int fieldVersion, string key)
    {
        var real = inner.Display(fieldKey, fieldVersion, key);
        if (fieldKey != field || fieldVersion != version || key != display) return real;
        if (!_done || !ReferenceEquals(real, _from))
        {
            (_from, _mapped, _done) = (real, map(real), true);
        }
        return _mapped;
    }
}
