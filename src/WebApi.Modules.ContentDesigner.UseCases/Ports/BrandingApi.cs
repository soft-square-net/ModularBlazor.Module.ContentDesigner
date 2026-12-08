using soft.square.net.ContentDesigner.Rendering.Model;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

/// <summary>
/// The tenant's brand, from the platform's branding core module (<c>GET /api/branding</c>): the colors and font an AMP
/// page uses instead of MudTail's default palette (it has no theme stylesheet). Never fails a page: null when there is no
/// brand or the module can't be reached.
/// </summary>
public interface IBrandingApi
{
    Task<RenderTheme?> ThemeAsync(CancellationToken ct);
}
