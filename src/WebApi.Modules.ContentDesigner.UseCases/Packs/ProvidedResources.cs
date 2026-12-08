using System.Text.Json.Nodes;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.WebApi.Contracts.Packs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Packs;

/// <summary>
/// DynamicFields as a pack sees it: the fields and displays the platform says will be there (the pack's own, and the
/// tenant's it requires), instead of asking DynamicFields over HTTP. So a pack can be planned before its fields exist,
/// and a tenant seed needs no user. Only what planning a template reads is answered.
/// </summary>
internal sealed class ProvidedResources(IReadOnlyList<PackResource> provided) : IFieldsApi, IDisplaysApi
{
    public const string FieldType = "dynamicfields.field";
    public const string DisplayType = "dynamicfields.display";

    /// <summary>A field's published version, whether it is a post, and its values (DynamicFields' facts).</summary>
    private sealed record Facts(int Version, string? Title, bool Root, IReadOnlyList<string>? Values);

    public bool HasField(string key) => provided.Any(r => r.Type == FieldType && r.Key == key);

    private Facts? Of(string key) =>
        provided.FirstOrDefault(r => r.Type == FieldType && r.Key == key)?.Facts is { ValueKind: JsonValueKind.Object } facts
            ? facts.Deserialize<Facts>(JsonSerializerOptions.Web)
            : null;

    public Task<IReadOnlyList<PostKindInfo>> ListPostKindsAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<PostKindInfo>>([.. provided.Where(r => r.Type == FieldType)
            .Select(r => (r.Key, Facts: Of(r.Key)))
            .Where(f => f.Facts is { Root: true, Version: > 0 })
            .Select(f => new PostKindInfo(f.Key, f.Facts!.Title ?? f.Key, null, "", null, f.Facts.Version))]);

    /// <summary>A pack's checks render no page head.</summary>
    public Task<soft.square.net.DynamicFields.Rendering.Model.RenderField?> GetRenderFieldAsync(string key, int version, CancellationToken ct) =>
        Task.FromResult<soft.square.net.DynamicFields.Rendering.Model.RenderField?>(null);

    public Task<FieldVersionInfo?> GetFieldVersionAsync(string key, int version, CancellationToken ct) =>
        Task.FromResult(Of(key) is { } facts
            ? new FieldVersionInfo(key, version, "",
                [.. (facts.Values ?? []).Select(v => new FieldValueInfo(v, v, "", false, false, null))], [])
            : null);

    public Task<IReadOnlyList<DisplayInfo>> ListAsync(string field, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<DisplayInfo>>([.. provided
            .Where(r => r.Type == DisplayType && r.Key.StartsWith(field + "/", StringComparison.Ordinal))
            .Select(r => new DisplayInfo(r.Key[(field.Length + 1)..], new Dictionary<string, string>(), true))]);

    private static NotSupportedException Unused() => new("A configuration pack's plan does not call this.");

    public Task<IReadOnlyList<ContentIssue>> ValidateAsync(JsonNode root, CancellationToken ct) => throw Unused();

    public Task<IReadOnlyList<ContentIssue>?> ValidateNodeAsync(string field, int fieldVersion, JsonElement content, JsonElement style,
        CancellationToken ct) => throw Unused();

    public Task<JsonLdResult?> BuildJsonLdAsync(JsonNode root, string? url, string? language,
        IReadOnlyDictionary<string, RenderAsset>? assets, IReadOnlyDictionary<string, string>? names, CancellationToken ct) => throw Unused();

    public Task<int?> VersionAsync(string field, string key, CancellationToken ct) => throw Unused();

    public Task SaveDraftAsync(string field, string key, int version, DisplayDraftSpec draft, CancellationToken ct) => throw Unused();

    public Task<DisplayExportAnswer> ExportAsync(IReadOnlyList<DisplayName> displays, CancellationToken ct) => throw Unused();

    public Task<IReadOnlyList<DisplayImportAnswer>> ImportAsync(JsonElement bundle, bool dryRun, IReadOnlyList<DisplayName> replace,
        IReadOnlyList<DisplayVersion> expected, CancellationToken ct) => throw Unused();

    public Task DeleteAsync(string field, string key, int version, CancellationToken ct) => throw Unused();
}

/// <summary>Collects the displays a template's export asks for, and takes none along: they are DynamicFields' to export.</summary>
internal sealed class WantedDisplays : IDisplaysApi
{
    public HashSet<DisplayName> Names { get; } = [];

    public Task<DisplayExportAnswer> ExportAsync(IReadOnlyList<DisplayName> displays, CancellationToken ct)
    {
        Names.UnionWith(displays);
        return Task.FromResult(new DisplayExportAnswer(JsonSerializer.SerializeToElement(new { }), []));
    }

    private static NotSupportedException Unused() => new("A template's export does not call this.");

    public Task<int?> VersionAsync(string field, string key, CancellationToken ct) => throw Unused();
    public Task SaveDraftAsync(string field, string key, int version, DisplayDraftSpec draft, CancellationToken ct) => throw Unused();
    public Task<IReadOnlyList<DisplayInfo>> ListAsync(string field, CancellationToken ct) => throw Unused();
    public Task<IReadOnlyList<DisplayImportAnswer>> ImportAsync(JsonElement bundle, bool dryRun, IReadOnlyList<DisplayName> replace,
        IReadOnlyList<DisplayVersion> expected, CancellationToken ct) => throw Unused();
    public Task DeleteAsync(string field, string key, int version, CancellationToken ct) => throw Unused();
}

/// <summary>
/// The caller as the template importer sees them during a pack: the platform's own installs (a tenant seed) have no
/// user, so they write as <see cref="DesignPackContributor.SystemAuthor"/> with the right to manage templates.
/// </summary>
internal sealed class SystemAccess : IAccessScopes
{
    public string? UserId => DesignPackContributor.SystemAuthor;
    public Task<bool> HasPermissionAsync(string permission, CancellationToken ct = default) => Task.FromResult(true);
    public Task<bool> HasPermissionAsync(string permission, IReadOnlyCollection<string> resourceScopes, CancellationToken ct = default) =>
        Task.FromResult(true);
    public Task<IReadOnlyList<string>> ScopesAsync(string permission, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<string>>([]);
    public Task<IReadOnlyCollection<string>> PermissionsAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyCollection<string>>([]);
    public Task<bool> UserHasPermissionAsync(string userId, string permission, IReadOnlyCollection<string> resourceScopes,
        CancellationToken ct = default) => Task.FromResult(false);
}
