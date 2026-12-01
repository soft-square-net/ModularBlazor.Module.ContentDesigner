using System.Globalization;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Http;

/// <summary>
/// <see cref="ITermsApi"/> over Keywords' and Taxonomies' lookup routes, through the gateway with the caller's token (the
/// service client's on a public page). Names only: whatever fails answers empty, and the page leaves those values out.
/// </summary>
public sealed class TermsApi(Gateway gateway, ILogger<TermsApi> logger) : ITermsApi
{
    /// <summary>The most ids one lookup asks for (they go in the query string).</summary>
    public const int Batch = 100;

    public Task<IReadOnlyDictionary<string, TermInfo>> ConceptsAsync(IReadOnlyCollection<string> ids, string? language, CancellationToken ct) =>
        LookupAsync<ConceptWire>("Keywords", "/api/keywords/concepts/lookup", ids,
            language is { Length: > 0 } ? "&language=" + Uri.EscapeDataString(language) : "",
            c => new TermInfo(c.Id.ToString(CultureInfo.InvariantCulture), c.Name, c.Slug), ct);

    public Task<IReadOnlyDictionary<string, TermInfo>> TermsAsync(IReadOnlyCollection<string> ids, CancellationToken ct) =>
        LookupAsync<TermWire>("Taxonomies", "/api/taxonomies/terms/lookup", ids, "",
            t => new TermInfo(t.Id.ToString(CultureInfo.InvariantCulture), t.Name, t.Slug, t.SchemeKey), ct);

    private async Task<IReadOnlyDictionary<string, TermInfo>> LookupAsync<T>(string service, string path, IReadOnlyCollection<string> ids,
        string extra, Func<T, TermInfo?> map, CancellationToken ct)
    {
        var result = new Dictionary<string, TermInfo>(StringComparer.Ordinal);
        // Both modules number their ids; anything else cannot name one.
        var numbers = ids.Select(id => int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : (int?)null)
            .OfType<int>().Distinct().ToList();
        foreach (var chunk in numbers.Chunk(Batch))
        {
            try
            {
                var query = string.Join('&', chunk.Select(n => "ids=" + n.ToString(CultureInfo.InvariantCulture))) + extra;
                using var response = await gateway.SendAsync(service, HttpMethod.Get, $"{path}?{query}", null, ct);
                if (!response.IsSuccessStatusCode)
                {
                    logger.LogDebug("{Service} answered {Status} to a name lookup; those values are left out.", service, (int)response.StatusCode);
                    break;
                }
                foreach (var item in await response.Content.ReadFromJsonAsync<List<T>>(Gateway.Json, ct) ?? [])
                    if (map(item) is { Name.Length: > 0 } info) result[info.Id] = info;
            }
            catch (Exception e) when (e is ExternalApiException or HttpRequestException or System.Text.Json.JsonException or NotSupportedException)
            {
                logger.LogDebug(e, "{Service} did not answer a name lookup; those values are left out.", service);
                break;
            }
        }
        return result;
    }

    private sealed record ConceptWire(int Id, string Slug, string Name);

    private sealed record TermWire(int Id, string SchemeKey, string Name, string Slug);
}
