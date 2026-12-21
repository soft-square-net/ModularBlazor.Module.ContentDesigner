using System.Net;
using System.Net.Http.Json;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;
using Df = soft.square.net.DynamicFields.Contracts;
using Catalog = soft.square.net.DynamicFields.Rendering.Catalog;
using Rendering = soft.square.net.DynamicFields.Rendering.Model;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Http;

/// <summary><see cref="IDisplaysApi"/> over DynamicFields' display routes, as the caller (never cached: drafts change).</summary>
public sealed class DisplaysApi(Gateway gateway) : IDisplaysApi
{
    private const string Service = "DynamicFields";

    private static string Path(string field, string key) =>
        $"/api/dynamicfields/fields/{Uri.EscapeDataString(field)}/displays/{Uri.EscapeDataString(key)}";

    public async Task<int?> VersionAsync(string field, string key, CancellationToken ct)
    {
        var wire = await Gateway.ReadAsync<Df.DisplayDetailDto>(Service,
            await gateway.SendAsync(Service, HttpMethod.Get, Path(field, key) + "?draft=true", null, ct), ct);
        return wire?.Version;
    }

    public async Task<IReadOnlyList<DisplayInfo>> ListAsync(string field, CancellationToken ct)
    {
        try
        {
            using var response = await gateway.SendAsync(Service, HttpMethod.Get,
                $"/api/dynamicfields/fields/{Uri.EscapeDataString(field)}/displays", null, ct);
            if (!response.IsSuccessStatusCode) return [];
            var items = await response.Content.ReadFromJsonAsync<List<Df.DisplaySummaryDto>>(Gateway.Json, ct) ?? [];
            return [.. items.Where(i => i.Key is { Length: > 0 })
                .Select(i => new DisplayInfo(i.Key, i.Title ?? new Dictionary<string, string>(), i.LatestRevision > 0))];
        }
        catch (HttpRequestException)
        {
            return [];
        }
    }

    private sealed record ImportWire(List<DisplayImportAnswer>? Items);

    private sealed record ExportWire(System.Text.Json.JsonElement Bundle, List<DisplayNotExported>? Missing);

    public async Task<DisplayExportAnswer> ExportAsync(IReadOnlyList<DisplayName> displays, CancellationToken ct)
    {
        using var response = await gateway.SendAsync(Service, HttpMethod.Post, "/api/dynamicfields/displays/export", new { items = displays }, ct);
        if (!response.IsSuccessStatusCode) throw await Gateway.FailureAsync(Service, response, ct);
        var wire = await response.Content.ReadFromJsonAsync<ExportWire>(Gateway.Json, ct)
            ?? throw new ExternalApiException(Service, (int)response.StatusCode, "An empty export.");
        return new DisplayExportAnswer(wire.Bundle, wire.Missing ?? []);
    }

    public async Task<IReadOnlyList<DisplayImportAnswer>> ImportAsync(System.Text.Json.JsonElement bundle, bool dryRun,
        IReadOnlyList<DisplayName> replace, IReadOnlyList<DisplayVersion> expected, CancellationToken ct)
    {
        using var response = await gateway.SendAsync(Service, HttpMethod.Post, "/api/dynamicfields/displays/import",
            new { bundle, dryRun, replace, expected }, ct);
        if (!response.IsSuccessStatusCode) throw await Gateway.FailureAsync(Service, response, ct);
        return (await response.Content.ReadFromJsonAsync<ImportWire>(Gateway.Json, ct))?.Items ?? [];
    }

    public async Task DeleteAsync(string field, string key, int version, CancellationToken ct)
    {
        using var response = await gateway.SendAsync(Service, HttpMethod.Delete, Path(field, key) + $"?version={version}", null, ct);
        if (!response.IsSuccessStatusCode) throw await Gateway.FailureAsync(Service, response, ct);
    }

    public async Task<IReadOnlyDictionary<DisplayRef, Rendering.ResolvedDisplay?>> ResolveAsync(IReadOnlyCollection<DisplayRef> displays, CancellationToken ct)
    {
        try { return await AnswersAsync(displays, orThrow: false, ct); }
        catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException)
        {
            return new Dictionary<DisplayRef, Rendering.ResolvedDisplay?>();
        }
    }

    public Task<IReadOnlyDictionary<DisplayRef, Rendering.ResolvedDisplay?>> ReadAsync(IReadOnlyCollection<DisplayRef> displays, CancellationToken ct) =>
        AnswersAsync(displays, orThrow: true, ct);

    private async Task<IReadOnlyDictionary<DisplayRef, Rendering.ResolvedDisplay?>> AnswersAsync(IReadOnlyCollection<DisplayRef> displays, bool orThrow,
        CancellationToken ct)
    {
        var result = new Dictionary<DisplayRef, Rendering.ResolvedDisplay?>();
        if (displays.Count == 0) return result;
        var items = displays.Select(d => new Catalog.DisplayRequest(d.Field, d.Version, d.Key)).ToList();
        using var response = await gateway.SendAsync(Service, HttpMethod.Post, "/api/dynamicfields/displays/resolve", new { items }, ct);
        if (!response.IsSuccessStatusCode)
        {
            if (!orThrow || response.StatusCode == HttpStatusCode.NotFound) return result;
            throw await Gateway.FailureAsync(Service, response, ct);
        }
        var answers = await response.Content.ReadFromJsonAsync<List<Catalog.DisplayResolution>>(Rendering.RenderJson.Options, ct) ?? [];
        foreach (var answer in answers)
            if (answer.Display is { } key)
                result[new DisplayRef(answer.Field, answer.Version, key)] = answer.FieldFound
                    ? answer.Displays.FirstOrDefault(d => !d.IsDraft) ?? answer.Displays.FirstOrDefault()
                    : null;
        return result;
    }

    public async Task SaveDraftAsync(string field, string key, int version, DisplayDraftSpec draft, CancellationToken ct)
    {
        var body = new { version, draft = new { title = draft.Title, trees = draft.Trees, fits = draft.Fits } };
        using var response = await gateway.SendAsync(Service, HttpMethod.Put, Path(field, key) + "/draft", body, ct);
        if (!response.IsSuccessStatusCode) throw await Gateway.FailureAsync(Service, response, ct);
    }
}
