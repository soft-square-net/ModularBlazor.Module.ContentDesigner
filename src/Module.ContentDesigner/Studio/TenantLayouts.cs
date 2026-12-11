using System.Text;
using System.Text.Json;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>A tenant's default for one workspace (new studio layout plan, S5): the dock layout to start from, and the panes it does not offer.</summary>
public sealed record TenantLayout(string Workspace, string? Layout, IReadOnlyList<string> Hidden, string UpdatedBy = "", DateTimeOffset UpdatedAt = default)
{
    public static TenantLayout? From(StudioLayoutDefaultDto? dto) => dto is null ? null
        : new(dto.Workspace, dto.Layout, [.. dto.Hidden ?? []], dto.UpdatedBy, dto.UpdatedAt);
}

/// <summary>Where the layout a workspace opens with came from.</summary>
public enum LayoutSource { BuiltIn, Tenant, User }

/// <summary>
/// Which layout wins (new studio layout plan, "Layouts: per user, per tenant"): the user's own saved layout, then the tenant's
/// default for the workspace, then the built-in one. The panes the tenant does not offer in a workspace are taken out of
/// the catalog first, so the merge on load (<see cref="DockLayouts.Merge"/>) drops them from any saved layout and still adds
/// the panes a saved layout lacks.
/// </summary>
public static class LayoutPrecedence
{
    /// <summary>The panes a tenant may not hide: the canvas is the studio, and the Layout manager must stay reachable.</summary>
    public static readonly IReadOnlyList<string> Required = ["canvas", "layouts"];

    public static bool CanHide(string localId) => !Required.Contains(localId);

    /// <summary>The layout that wins: the user's, else the tenant's, else the built-in one.</summary>
    public static (LayoutSource Source, string Json) Resolve(string? user, TenantLayout? tenant, string builtIn) =>
        IsLayout(user) ? (LayoutSource.User, user!)
        : IsLayout(tenant?.Layout) ? (LayoutSource.Tenant, tenant!.Layout!)
        : (LayoutSource.BuiltIn, builtIn);

    /// <summary>The layout the dock starts from when the user has none saved: the tenant's default, else the built-in one.</summary>
    public static string Initial(TenantLayout? tenant, string builtIn) => Resolve(null, tenant, builtIn).Json;

    /// <summary>The panes of a workspace the tenant offers (the hidden ones are left out; a required pane is never hidden).</summary>
    public static IReadOnlyList<PlacedPane> Offered(IReadOnlyList<PlacedPane> panes, TenantLayout? tenant) =>
        tenant is null || tenant.Hidden.Count == 0 ? panes
        : [.. panes.Where(p => !tenant.Hidden.Contains(StudioWorkspaces.LocalId(p.Pane.Id)) || !CanHide(StudioWorkspaces.LocalId(p.Pane.Id)))];

    private static bool IsLayout(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException) { return false; }
    }
}

/// <summary>
/// The tenant's defaults through <c>GET/PUT/DELETE /studio-layouts</c> (reads: any studio user; writes: <c>contentdesigner.layouts.manage</c>,
/// checked by the server). A failed read is no defaults (the studio starts from the built-in layout); a failed write says so (null / false).
/// </summary>
public sealed class TenantLayouts(Func<ContentDesignerClient> api)
{
    /// <summary>A default (layout and hidden list together) is at most 16 KiB.</summary>
    public const int MaxBytes = 16 * 1024;

    public static bool Fits(string? layout, IEnumerable<string> hidden) =>
        Encoding.UTF8.GetByteCount(layout ?? "") + Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(hidden)) <= MaxBytes;

    public async Task<IReadOnlyList<TenantLayout>> ListAsync(CancellationToken ct = default)
    {
        try { return [.. (await api().ListStudioLayoutDefaultsAsync(ct)).Select(d => TenantLayout.From(d)!)]; }
        catch (Exception e) when (e is not OperationCanceledException) { return []; }
    }

    public async Task<TenantLayout?> SetAsync(string workspace, string? layout, IReadOnlyList<string> hidden, CancellationToken ct = default)
    {
        if (!Fits(layout, hidden)) return null;
        try { return TenantLayout.From(await api().SetStudioLayoutDefaultAsync(workspace, new LayoutDefaultRequest { Layout = layout, Hidden = hidden }, ct)); }
        catch (Exception e) when (e is ContentDesignerApiException or HttpRequestException or JsonException) { return null; }
    }

    public async Task<bool> RestoreAsync(string workspace, CancellationToken ct = default)
    {
        try
        {
            await api().RestoreStudioLayoutDefaultAsync(workspace, ct);
            return true;
        }
        catch (Exception e) when (e is ContentDesignerApiException or HttpRequestException) { return false; }
    }
}
