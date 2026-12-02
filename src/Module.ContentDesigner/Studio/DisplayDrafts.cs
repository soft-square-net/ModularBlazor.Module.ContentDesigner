using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// A display's draft as DynamicFields gives it (<c>GET /fields/{key}/displays/{display}?draft=true</c>): its title, what it
/// fits, its trees as JSON and the <see cref="Version"/> a save names (0: the display doesn't exist yet).
/// </summary>
public sealed record DisplayDraft(string Field, string Key, IReadOnlyDictionary<string, string> Title, string? Fits, JsonObject Trees, int Version,
    int LatestRevision = 0, bool HasDraftChanges = false);

/// <summary>DynamicFields refused a display draft or its publishing; the message says why.</summary>
public sealed class DisplayDraftException(string message, HttpStatusCode? status = null) : Exception(message)
{
    public HttpStatusCode? Status { get; } = status;
}

/// <summary>Where the studio reads and writes display drafts (an interface so tests need no DynamicFields).</summary>
public interface IDisplayDrafts
{
    /// <summary>The display's draft, or null when the field has no display by that key.</summary>
    Task<DisplayDraft?> GetAsync(string field, string key, CancellationToken ct = default);

    /// <summary>Saves the draft (version 0 creates the display) and answers it as saved. Needs <c>dynamicfields.displays</c>.</summary>
    Task<DisplayDraft> SaveAsync(DisplayDraft draft, CancellationToken ct = default);

    /// <summary>Publishes the draft as the display's next revision. Needs <c>dynamicfields.displays</c>.</summary>
    Task<DisplayDraft> PublishAsync(string field, string key, int version, CancellationToken ct = default);
}

/// <summary>
/// <see cref="IDisplayDrafts"/> over DynamicFields' display routes, called from the browser as the signed-in user (as the
/// Display row's list and the canvas's resolve are): DynamicFields decides who may save and publish
/// (<c>dynamicfields.displays</c>).
/// </summary>
public sealed class HttpDisplayDrafts(HttpClient http) : IDisplayDrafts
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Wire(string Field, string Key, Dictionary<string, string>? Title, string? Fits, JsonObject? Trees, int Version,
        int LatestRevision, bool HasDraftChanges);

    private static string Path(string field, string key) =>
        $"api/dynamicfields/fields/{Uri.EscapeDataString(field)}/displays/{Uri.EscapeDataString(key)}";

    public async Task<DisplayDraft?> GetAsync(string field, string key, CancellationToken ct = default)
    {
        using var response = await http.GetAsync(Path(field, key) + "?draft=true", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        return await ReadAsync(response, ct);
    }

    public async Task<DisplayDraft> SaveAsync(DisplayDraft draft, CancellationToken ct = default)
    {
        var body = new { version = draft.Version, draft = new { title = draft.Title, trees = draft.Trees, fits = draft.Fits } };
        using var response = await http.PutAsJsonAsync(Path(draft.Field, draft.Key) + "/draft", body, Json, ct);
        return await ReadAsync(response, ct);
    }

    public async Task<DisplayDraft> PublishAsync(string field, string key, int version, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync(Path(field, key) + "/publish", new { version }, Json, ct);
        return await ReadAsync(response, ct);
    }

    private static async Task<DisplayDraft> ReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode) throw new DisplayDraftException(await ProblemAsync(response, ct), response.StatusCode);
        var wire = await response.Content.ReadFromJsonAsync<Wire>(Json, ct) ?? throw new DisplayDraftException(L["DynamicFields answered nothing."]);
        return new DisplayDraft(wire.Field, wire.Key, wire.Title ?? [], wire.Fits, wire.Trees ?? [], wire.Version, wire.LatestRevision, wire.HasDraftChanges);
    }

    /// <summary>A refusal's words: the problem's detail (or title), else the status.</summary>
    internal static async Task<string> ProblemAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.StatusCode == HttpStatusCode.Forbidden)
            return L["Changing displays needs the right to edit displays (dynamicfields.displays)."];
        try
        {
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
            foreach (var name in new[] { "detail", "title" })
                if (problem.ValueKind == JsonValueKind.Object && problem.TryGetProperty(name, out var text) && text.ValueKind == JsonValueKind.String
                    && text.GetString() is { Length: > 0 } words)
                    return words;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException) { }
        return L["DynamicFields refused it ({0}).", (int)response.StatusCode];
    }
}
