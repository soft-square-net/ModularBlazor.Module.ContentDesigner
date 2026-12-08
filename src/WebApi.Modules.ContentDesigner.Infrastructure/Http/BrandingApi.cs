using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Http;

/// <summary>
/// <see cref="IBrandingApi"/> over the branding core module's public read (<c>GET /api/branding</c>, anonymous, the
/// request's tenant), through the gateway. Kept a few minutes per tenant; a failure answers null (the default palette)
/// and is kept a minute, so a missing module costs one call a minute.
/// </summary>
public sealed class BrandingApi(Gateway gateway, IMemoryCache cache, ITenantContext tenant, ILogger<BrandingApi> logger) : IBrandingApi
{
    private const string Service = "Branding";
    public static readonly TimeSpan Keep = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan KeepFailure = TimeSpan.FromMinutes(1);

    private sealed record BrandWire(string? Primary, string? Secondary, string? Font);

    private sealed record Cached(RenderTheme? Theme);

    public async Task<RenderTheme?> ThemeAsync(CancellationToken ct)
    {
        var key = $"contentdesigner:brand:{tenant.TenantId}";
        if (cache.TryGetValue(key, out Cached? hit) && hit is not null) return hit.Theme;
        RenderTheme? theme = null;
        var keep = Keep;
        try
        {
            var brand = await Gateway.ReadAsync<BrandWire>(Service, await gateway.SendAsync(Service, HttpMethod.Get, "/api/branding", null, ct), ct);
            theme = brand is null ? null : new RenderTheme(brand.Primary, brand.Secondary, brand.Font).Safe();
        }
        catch (Exception e) when (e is ExternalApiException or System.Text.Json.JsonException)
        {
            logger.LogWarning("The tenant's brand could not be read ({Detail}); AMP pages use the default palette.", e.Message);
            keep = KeepFailure;
        }
        cache.Set(key, new Cached(theme), new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = keep, Size = 1 });
        return theme;
    }
}
