using System.Net.Http.Json;
using System.Text.Json;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// Whether the tenant publishes AMP pages: Module.Seo's publication profile, as its public site settings give it
/// (<c>GET /api/seo/site/settings.json</c>, anonymous, the tenant from the host or <c>X-Tenant</c>). An interface so tests
/// need no Module.Seo.
/// </summary>
public interface ITenantAmp
{
    /// <summary>true or false as Module.Seo says; null when it can't say (not installed, unreachable, an odd answer).</summary>
    Task<bool?> AmpAsync(CancellationToken ct = default);
}

/// <summary>
/// <see cref="ITenantAmp"/> over Module.Seo's site settings, from the browser through the gateway. Any failure answers null,
/// and the studio then keeps offering the AMP view (the behaviour before Module.Seo had the setting).
/// </summary>
public sealed class HttpTenantAmp(HttpClient http, string? tenant = null) : ITenantAmp
{
    public const string Path = "api/seo/site/settings.json";

    private sealed record Wire(bool? Amp);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<bool?> AmpAsync(CancellationToken ct = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Path);
            if (tenant is { Length: > 0 }) request.Headers.TryAddWithoutValidation("X-Tenant", tenant);
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return null;
            return (await response.Content.ReadFromJsonAsync<Wire>(Json, ct))?.Amp;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException or InvalidOperationException
                                       || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return null;
        }
    }
}
