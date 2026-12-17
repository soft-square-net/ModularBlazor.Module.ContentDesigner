using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Caching.Memory;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;
// DynamicFields' own wire types; this module's ContentIssue (Ports) is what the use cases see.
using Df = soft.square.net.DynamicFields.Contracts;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Http;

/// <summary>
/// <see cref="IFieldsApi"/> over DynamicFields' HTTP API (<c>/api/dynamicfields</c>). Published field versions never
/// change, so they are cached per tenant for a day.
/// </summary>
public sealed class FieldsApi(Gateway gateway, IMemoryCache cache, ITenantContext tenant) : IFieldsApi
{
    private const string Service = "DynamicFields";

    private sealed record PropertyWire(string Key, string? Label, JsonElement Kind, bool Required, bool Multiple, string? SchemaProperty,
        string? HelpText = null, int? MaxLength = null, decimal? Minimum = null, decimal? Maximum = null, List<string>? Options = null,
        List<string>? Accept = null, JsonElement? Lookup = null, ReferenceWire? Reference = null, FieldValueRules? Rules = null);

    /// <summary>A Reference value's targets (DynamicFields' <c>ReferenceTarget</c>); its relation as a name or a number.</summary>
    private sealed record ReferenceWire(List<string>? PostKinds, JsonElement Relation);

    private sealed record StyleWire(string Key, List<string>? Values, bool Responsive);

    private sealed record SnapshotWire(string Key, int Version, string? Title, string? SchemaType, List<PropertyWire>? Properties, List<StyleWire>? Style,
        string? EditorDialog = null);

    private sealed record VersionWire(SnapshotWire Field);

    private sealed record RootPostFieldWire(string Key, string? Title, string? Description, string? SchemaType, string? UrlPrefix, int Version);

    public async Task<IReadOnlySet<string>?> EmbedProvidersAsync(CancellationToken ct)
    {
        var settings = await Gateway.ReadAsync<Df.Embeds.EmbedSettingsDto>(Service,
            await gateway.SendAsync(Service, HttpMethod.Get, "/api/dynamicfields/embeds/settings", null, ct), ct);
        return settings is null ? null : new HashSet<string>(settings.Providers.Where(p => p.Allowed).Select(p => p.Key), StringComparer.Ordinal);
    }

    public async Task<DynamicFields.Rendering.Host.RenderEmbed?> EmbedAsync(string url, CancellationToken ct)
    {
        var preview = await Gateway.ReadAsync<Df.Embeds.EmbedPreview>(Service,
            await gateway.SendAsync(Service, HttpMethod.Get, "/api/dynamicfields/embeds/preview?url=" + Uri.EscapeDataString(url), null, ct), ct);
        return preview is { Title: { Length: > 0 } } or { AuthorName: { Length: > 0 } }
            ? new DynamicFields.Rendering.Host.RenderEmbed(preview.Title, preview.AuthorName, preview.ThumbnailUrl) : null;
    }

    public async Task<IReadOnlyList<PostKindInfo>> ListPostKindsAsync(CancellationToken ct)
    {
        var items = await Gateway.ReadAsync<List<RootPostFieldWire>>(Service,
            await gateway.SendAsync(Service, HttpMethod.Get, "/api/dynamicfields/catalog/root-post-fields", null, ct), ct);
        return [.. (items ?? []).Select(f => new PostKindInfo(f.Key, string.IsNullOrWhiteSpace(f.Title) ? f.Key : f.Title, f.Description,
            f.SchemaType ?? "", f.UrlPrefix, f.Version))];
    }

    public async Task<FieldVersionInfo?> GetFieldVersionAsync(string key, int version, CancellationToken ct)
    {
        var cacheKey = $"contentdesigner-field|{tenant.TenantId}|{key}|{version}";
        if (version > 0 && cache.TryGetValue(cacheKey, out FieldVersionInfo? hit)) return hit;

        var wire = await Gateway.ReadAsync<VersionWire>(Service,
            await gateway.SendAsync(Service, HttpMethod.Get, $"/api/dynamicfields/fields/{Uri.EscapeDataString(key)}/versions/{version}", null, ct), ct);
        if (wire?.Field is not { } field) return null;

        var info = new FieldVersionInfo(field.Key, field.Version, field.SchemaType ?? "",
            [.. (field.Properties ?? []).Select(p => new FieldValueInfo(p.Key, p.Label ?? p.Key, Kind(p.Kind), p.Required, p.Multiple, p.SchemaProperty,
                new FieldValueForm(p.HelpText, p.MaxLength, p.Minimum, p.Maximum, p.Options, p.Accept,
                    p.Lookup is { ValueKind: JsonValueKind.Object } lookup ? lookup.Clone() : null), Relation(p.Reference), p.Rules))],
            [.. (field.Style ?? []).Select(s => new FieldStyleInfo(s.Key, s.Values ?? [], s.Responsive))],
            string.IsNullOrWhiteSpace(field.Title) ? null : field.Title,
            string.IsNullOrWhiteSpace(field.EditorDialog) ? null : field.EditorDialog.Trim(),
            ListsStyles: field.Style is not null);
        if (version > 0)
            cache.Set(cacheKey, info, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(1), Size = 1 });
        return info;
    }

    public Task<soft.square.net.DynamicFields.Rendering.Model.RenderField?> GetRenderFieldAsync(string key, int version, CancellationToken ct) =>
        RenderFieldAsync(key, version, orThrow: false, ct);

    public Task<soft.square.net.DynamicFields.Rendering.Model.RenderField?> ReadRenderFieldAsync(string key, int version, CancellationToken ct) =>
        RenderFieldAsync(key, version, orThrow: true, ct);

    private async Task<soft.square.net.DynamicFields.Rendering.Model.RenderField?> RenderFieldAsync(string key, int version, bool orThrow, CancellationToken ct)
    {
        var cacheKey = $"contentdesigner-render-field|{tenant.TenantId}|{key}|{version}";
        if (version > 0 && cache.TryGetValue(cacheKey, out soft.square.net.DynamicFields.Rendering.Model.RenderField? hit)) return hit;

        using var response = await gateway.SendAsync(Service, HttpMethod.Get, $"/api/dynamicfields/fields/{Uri.EscapeDataString(key)}/versions/{version}", null, ct);
        if (!response.IsSuccessStatusCode)
        {
            // An anonymous caller may not read DynamicFields: the page then has the minimal head.
            if (!orThrow || response.StatusCode == HttpStatusCode.NotFound) return null;
            throw await Gateway.FailureAsync(Service, response, ct);
        }
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(soft.square.net.DynamicFields.Rendering.Model.RenderJson.Options, ct);
        var field = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("field", out var f)
            ? f.Deserialize<soft.square.net.DynamicFields.Rendering.Model.RenderField>(soft.square.net.DynamicFields.Rendering.Model.RenderJson.Options)
            : null;
        if (field is null && orThrow) throw new JsonException($"DynamicFields answered for version {version} of '{key}' without a field.");
        if (field is not null && version > 0)
            cache.Set(cacheKey, field, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(1), Size = 1 });
        return field;
    }

    public async Task<IReadOnlyList<ContentIssue>> ValidateAsync(JsonNode root, CancellationToken ct)
    {
        using var response = await gateway.SendAsync(Service, HttpMethod.Post, "/api/dynamicfields/content/validate", new { root }, ct);
        if (!response.IsSuccessStatusCode) throw await Gateway.FailureAsync(Service, response, ct);
        return await IssuesAsync(response, ct);
    }

    public async Task<IReadOnlyList<ContentIssue>?> ValidateNodeAsync(string field, int fieldVersion, JsonElement content, JsonElement style, CancellationToken ct)
    {
        using var response = await gateway.SendAsync(Service, HttpMethod.Post, "/api/dynamicfields/content/validate-node",
            new Df.NodeValues(field, fieldVersion, content, style), ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        if (!response.IsSuccessStatusCode) throw await Gateway.FailureAsync(Service, response, ct);
        return await IssuesAsync(response, ct);
    }

    /// <summary>DynamicFields sends errors and advice apart; one list here, each marked (an older DynamicFields sends no warnings).</summary>
    private static async Task<IReadOnlyList<ContentIssue>> IssuesAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var report = await response.Content.ReadFromJsonAsync<Df.ContentReport>(Gateway.Json, ct);
        return
        [
            .. (report?.Issues ?? []).Select(i => new ContentIssue(i.Path, i.Message, Code: i.Code, Args: i.Args)),
            .. (report?.Warnings ?? []).Select(i => new ContentIssue(i.Path, i.Message, Warning: true, i.Code, i.Args))
        ];
    }

    public Task<JsonLdResult?> BuildJsonLdAsync(JsonNode root, string? url, string? language, IReadOnlyDictionary<string, RenderAsset>? assets,
        IReadOnlyDictionary<string, string>? names, CancellationToken ct) =>
        BuildJsonLdAsync(root, url, language, assets, names, null, ct);

    public async Task<JsonLdResult?> BuildJsonLdAsync(JsonNode root, string? url, string? language, IReadOnlyDictionary<string, RenderAsset>? assets,
        IReadOnlyDictionary<string, string>? names, IReadOnlyDictionary<string, ReferencedPost>? references, CancellationToken ct)
    {
        var body = new
        {
            root,
            assets = assets?.ToDictionary(a => a.Key, a => new Df.JsonLdAsset(a.Value.Url, a.Value.Width, a.Value.Height, a.Value.EncodingFormat)),
            names = names is { Count: > 0 } ? names : null,
            url,
            language,
            // DynamicFields 1.0.0-preview.6: the posts Reference values name, each under its field's relation.
            references = references is { Count: > 0 } ? references.ToDictionary(r => r.Key, r => new Df.JsonLdReference(r.Value.Path, r.Value.Title, r.Value.Type)) : null
        };
        using var response = await gateway.SendAsync(Service, HttpMethod.Post, "/api/dynamicfields/content/jsonld", body, ct);
        // An anonymous caller may not read DynamicFields, and a kind may have no published version: no JSON-LD then.
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound) return null;
        if (!response.IsSuccessStatusCode) throw await Gateway.FailureAsync(Service, response, ct);
        var wire = await response.Content.ReadFromJsonAsync<Df.JsonLdReport>(Gateway.Json, ct);
        return wire is null ? null : new JsonLdResult(wire.JsonLd.GetRawText(), [.. (wire.Skipped ?? []).Select(i => new ContentIssue(i.Path, i.Message, Code: i.Code, Args: i.Args))]);
    }

    /// <summary>A Reference value's relation, written as its name (Mentions, Citation, IsPartOf) or its number; null when it has none.</summary>
    private static string? Relation(ReferenceWire? reference) => reference?.Relation.ValueKind switch
    {
        JsonValueKind.String => reference.Relation.GetString() is { Length: > 0 } name ? name : null,
        JsonValueKind.Number when reference.Relation.TryGetInt32(out var n) => n switch { 1 => "Citation", 2 => "IsPartOf", _ => "Mentions" },
        _ => null
    };

    /// <summary>A property kind, written as its name (Text, Asset, ...) or its number.</summary>
    private static string Kind(JsonElement kind) => kind.ValueKind switch
    {
        JsonValueKind.String => kind.GetString() ?? "Text",
        JsonValueKind.Number when kind.TryGetInt32(out var n) => n switch
        {
            0 => "Text", 1 => "RichText", 2 => "Integer", 3 => "Decimal", 4 => "Boolean", 5 => "Date", 6 => "DateTime",
            7 => "Url", 8 => "Choice", 9 => "Asset", 10 => "Keyword", 11 => "Term", 12 => "Lookup", 13 => "User", 14 => "Reference", 15 => "Embed", _ => "Text"
        },
        _ => "Text"
    };
}
