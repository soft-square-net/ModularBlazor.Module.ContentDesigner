using System.Net;
using System.Net.Http.Json;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Http;

/// <summary><see cref="IDisplaysApi"/> over DynamicFields' display routes, as the caller (never cached: drafts change).</summary>
public sealed class DisplaysApi(Gateway gateway) : IDisplaysApi
{
    private const string Service = "DynamicFields";

    private sealed record DetailWire(int Version);

    private static string Path(string field, string key) =>
        $"/api/dynamicfields/fields/{Uri.EscapeDataString(field)}/displays/{Uri.EscapeDataString(key)}";

    public async Task<int?> VersionAsync(string field, string key, CancellationToken ct)
    {
        var wire = await Gateway.ReadAsync<DetailWire>(Service,
            await gateway.SendAsync(Service, HttpMethod.Get, Path(field, key) + "?draft=true", null, ct), ct);
        return wire?.Version;
    }

    public async Task SaveDraftAsync(string field, string key, int version, DisplayDraftSpec draft, CancellationToken ct)
    {
        var body = new { version, draft = new { title = draft.Title, trees = draft.Trees, fits = draft.Fits } };
        using var response = await gateway.SendAsync(Service, HttpMethod.Put, Path(field, key) + "/draft", body, ct);
        if (!response.IsSuccessStatusCode) throw await Gateway.FailureAsync(Service, response, ct);
    }
}
