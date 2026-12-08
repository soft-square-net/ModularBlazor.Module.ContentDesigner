namespace soft.square.net.ContentDesigner.Rendering;

/// <summary>
/// The web page's look of embeds (block.embed's consent placeholder, DynamicFields' EmbedMarkup), added once to a page
/// that has one: theme tokens only (the palette's variables, which follow the light and dark themes), logical properties
/// so it mirrors in right-to-left pages. The AMP page's rules are in <see cref="Amp.AmpStyles"/>.
/// </summary>
public static class EmbedStyles
{
    public const string Web =
        "[data-df-embed]{margin:0 0 1rem}" +
        "[data-df-embed-consent]{display:grid;gap:.5rem;padding:1rem;border:1px solid var(--mud-palette-lines-default);" +
        "border-radius:var(--mud-default-borderradius,8px);background:var(--mud-palette-surface);color:var(--mud-palette-text-primary)}" +
        "[data-df-embed-consent] p{margin:0}" +
        "[data-df-embed-title]{font-weight:600}" +
        "[data-df-embed-author],[data-df-embed-note]{font-size:.875rem;color:var(--mud-palette-text-secondary)}" +
        "[data-df-embed-actions]{display:flex;flex-wrap:wrap;gap:.5rem 1rem;align-items:center}" +
        "[data-df-embed-load]{padding:.375rem 1rem;border:0;border-radius:var(--mud-default-borderradius,8px);cursor:pointer;" +
        "background:var(--mud-palette-primary);color:var(--mud-palette-primary-text,var(--mud-palette-primary-contrast))}" +
        "[data-df-embed-load]:focus-visible{outline:2px solid var(--mud-palette-primary);outline-offset:2px}" +
        "[data-df-embed-open]{color:var(--mud-palette-primary)}" +
        "[data-df-embed] iframe{display:block;inline-size:100%;block-size:auto;border:0}" +
        "[data-df-embed] figcaption{margin-block-start:.5rem;font-size:.875rem;color:var(--mud-palette-text-secondary)}" +
        "[data-df-embed-card]{display:grid;gap:.25rem;padding:.75rem 1rem;border:1px dashed var(--mud-palette-lines-default);" +
        "border-radius:var(--mud-default-borderradius,8px);background:var(--mud-palette-background-gray,var(--mud-palette-surface))}" +
        "[data-df-embed-card] p{margin:0}" +
        "[data-df-embed-provider]{font-size:.75rem;font-weight:600;color:var(--mud-palette-primary)}" +
        "[data-df-embed-thumbnail]{max-inline-size:12rem;block-size:auto;border-radius:var(--mud-default-borderradius,8px)}" +
        "[data-df-embed-card] a{overflow-wrap:anywhere;font-size:.8125rem}";
}
