using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace soft.square.net.Module.ContentDesigner.WidgetsDesigner.Api;

/// <summary>A post's overrides (Widgets W3 contract, section 3): the areas and the widget ids it switches off.</summary>
public sealed record PostOverrides(
    [property: JsonPropertyName("postPublicId")] string PostPublicId,
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("hideAreas")] IReadOnlyList<string> HideAreas,
    [property: JsonPropertyName("hideWidgets")] IReadOnlyList<string> HideWidgets)
{
    public static PostOverrides None(string postPublicId) => new(postPublicId, 0, [], []);

    public bool IsEmpty => HideAreas.Count == 0 && HideWidgets.Count == 0;
}

/// <summary>A widget of the tenant's settings, as the pane lists it (id, type, the titles by language).</summary>
public sealed record WidgetInfo(string Id, string Type, bool Enabled, string Area, IReadOnlyDictionary<string, string> Titles)
{
    /// <summary>The title in <paramref name="language"/>, else Arabic, English, any other, else the id.</summary>
    public string TitleIn(string language) =>
        Titles.TryGetValue(language, out var own) && own.Length > 0 ? own
        : Titles.TryGetValue("ar", out var ar) && ar.Length > 0 ? ar
        : Titles.TryGetValue("en", out var en) && en.Length > 0 ? en
        : Titles.Values.FirstOrDefault(t => t.Length > 0) ?? Id;
}

public enum ApiStatus { Ok, Forbidden, NotFound, Conflict, Invalid, Unavailable }

/// <summary>What a call answered: a status and, for <see cref="ApiStatus.Ok"/>, the value. Never an exception: Widgets down must not break designing.</summary>
public sealed record ApiResult<T>(ApiStatus Status, T? Value = default, string? Detail = null)
{
    public bool Ok => Status == ApiStatus.Ok;
}

/// <summary>
/// The Widgets API as the pane uses it (Widgets W3 contract, section 3, and the W1 settings read), over the gateway's HTTP client.
/// Every failure (a status, a timeout, a body that does not parse) becomes an <see cref="ApiResult{T}"/>; nothing throws.
/// </summary>
public sealed class WidgetsApi(HttpClient http)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string OverridesPath(string postPublicId) => $"api/widgets/posts/{Uri.EscapeDataString(postPublicId)}/overrides";

    public async Task<ApiResult<PostOverrides>> GetOverridesAsync(string postPublicId, CancellationToken ct = default) =>
        await Send(() => http.GetAsync(OverridesPath(postPublicId), ct), r => Read(r, postPublicId, ct));

    /// <summary>Saves the lists at <paramref name="version"/>; 409 is <see cref="ApiStatus.Conflict"/> (somebody saved first), 400 is <see cref="ApiStatus.Invalid"/>.</summary>
    public async Task<ApiResult<PostOverrides>> PutOverridesAsync(string postPublicId, int version, IEnumerable<string> hideAreas, IEnumerable<string> hideWidgets,
        CancellationToken ct = default) =>
        await Send(() => http.PutAsJsonAsync(OverridesPath(postPublicId), new { version, hideAreas = hideAreas.ToArray(), hideWidgets = hideWidgets.ToArray() }, Json, ct),
            r => Read(r, postPublicId, ct));

    public async Task<ApiResult<bool>> DeleteOverridesAsync(string postPublicId, CancellationToken ct = default) =>
        await Send(() => http.DeleteAsync(OverridesPath(postPublicId), ct), _ => Task.FromResult(true));

    /// <summary>The tenant's widgets (GET /api/widgets/settings, needs widgets.read): the pane's list of switches.</summary>
    public async Task<ApiResult<IReadOnlyList<WidgetInfo>>> GetWidgetsAsync(CancellationToken ct = default) =>
        await Send(() => http.GetAsync("api/widgets/settings", ct), async r =>
        {
            using var document = await JsonDocument.ParseAsync(await r.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var widgets = new List<WidgetInfo>();
            if (document.RootElement.TryGetProperty("areas", out var areas) && areas.ValueKind == JsonValueKind.Object)
                foreach (var area in areas.EnumerateObject().Where(a => a.Value.ValueKind == JsonValueKind.Array))
                    foreach (var item in area.Value.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String) continue;
                        var titles = new Dictionary<string, string>();
                        if (item.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.Object)
                            foreach (var t in title.EnumerateObject().Where(t => t.Value.ValueKind == JsonValueKind.String))
                                titles[t.Name] = t.Value.GetString()!;
                        widgets.Add(new WidgetInfo(id.GetString()!, item.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String ? type.GetString()! : "",
                            !item.TryGetProperty("enabled", out var enabled) || enabled.ValueKind != JsonValueKind.False, area.Name, titles));
                    }
            return (IReadOnlyList<WidgetInfo>)widgets;
        });

    private static async Task<PostOverrides> Read(HttpResponseMessage response, string postPublicId, CancellationToken ct)
    {
        var read = await response.Content.ReadFromJsonAsync<PostOverrides>(Json, ct) ?? PostOverrides.None(postPublicId);
        return read with { HideAreas = read.HideAreas ?? [], HideWidgets = read.HideWidgets ?? [], PostPublicId = read.PostPublicId ?? postPublicId };
    }

    private static async Task<ApiResult<T>> Send<T>(Func<Task<HttpResponseMessage>> call, Func<HttpResponseMessage, Task<T>> read)
    {
        try
        {
            using var response = await call();
            return response.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new ApiResult<T>(ApiStatus.Forbidden),
                HttpStatusCode.NotFound => new ApiResult<T>(ApiStatus.NotFound),
                HttpStatusCode.Conflict => new ApiResult<T>(ApiStatus.Conflict),
                HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => new ApiResult<T>(ApiStatus.Invalid, Detail: await Detail(response)),
                _ when response.IsSuccessStatusCode => new ApiResult<T>(ApiStatus.Ok, await read(response)),
                _ => new ApiResult<T>(ApiStatus.Unavailable),
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or OperationCanceledException or NotSupportedException
                                       or InvalidOperationException or Microsoft.AspNetCore.Components.WebAssembly.Authentication.AccessTokenNotAvailableException)
        {
            return new ApiResult<T>(ApiStatus.Unavailable);
        }
    }

    private static async Task<string?> Detail(HttpResponseMessage response)
    {
        try
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return document.RootElement.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.String ? detail.GetString() : null;
        }
        catch (JsonException) { return null; }
    }
}
