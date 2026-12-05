using soft.square.net.ModularBlazor.Abstractions;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// The picker a theme color or font token opens (DynamicFields v2's agreed rule: each kind has preferred pickers, the
/// first installed one is used, else the select): the first dialog of the user's catalog that provides
/// <c>picker:color</c> / <c>picker:font</c> (the platform's <c>platform/pick-color</c> and <c>platform/pick-font</c>, or a
/// module's), then the platform's dialogs by id for a host that lists them without capabilities. The call travels as
/// JSON, so the studio needs no newer platform package: <c>{ multiple: false, selected: [token], values, label }</c>,
/// answered with <c>{ ids: [token], items }</c>.
/// </summary>
public static class ThemePickers
{
    /// <summary>The picker capability of a token type (<see cref="Tokens.TypeOf"/>), or null.</summary>
    public static string? CapabilityOf(string type) => type switch
    {
        "color" => "picker:color",
        "font" => "picker:font",
        _ => null
    };

    /// <summary>The dialog to open for a token, or null (the select is the control).</summary>
    public static string? For(IModuleDialogs? dialogs, string token)
    {
        if (dialogs is null || CapabilityOf(Tokens.TypeOf(token)) is not { } capability) return null;
        if (dialogs.FindProvider(capability) is { } provider) return provider;
        var known = capability == "picker:color" ? "platform/pick-color" : "platform/pick-font";
        return dialogs.IsAvailable(known) ? known : null;
    }

    /// <summary>Opens the picker; the token picked (one of <paramref name="values"/>), or null when canceled.</summary>
    public static async Task<string?> PickAsync(IModuleDialogs dialogs, string dialogId, string label, IReadOnlyList<string> values, string? current)
    {
        var result = await dialogs.ShowAsync(dialogId,
            new { multiple = false, selected = current is { Length: > 0 } ? new[] { current } : [], values, label },
            new DialogOptions { Title = label });
        if (result.Canceled) return null;
        var picked = result.As<PickerResult>()?.Ids?.FirstOrDefault();
        return picked is not null && values.Contains(picked) ? picked : null;
    }

    /// <summary>
    /// The CSS of a theme color token for a swatch: MudTail's <c>--mb-color-*</c> variable, falling back to the palette color
    /// it maps (an older stylesheet). Follows the dark theme.
    /// </summary>
    public static string Swatch(string color) => $"var(--mb-color-{color}, var({color switch
    {
        "primary" or "brand-1" => "--mud-palette-primary",
        "secondary" or "brand-2" => "--mud-palette-secondary",
        "surface" => "--mud-palette-surface",
        "muted" => "--mud-palette-text-secondary",
        "accent" => "--mud-palette-info",
        _ => "--mud-palette-text-primary"
    }}))";

    /// <summary>The CSS font family of a theme font token, for a sample.</summary>
    public static string FontFamily(string font) => $"var(--mb-font-{font}, {font switch
    {
        "serif" => "Georgia, serif",
        "mono" => "ui-monospace, Consolas, monospace",
        "sans" => "system-ui, sans-serif",
        _ => "inherit"
    }})";
}
