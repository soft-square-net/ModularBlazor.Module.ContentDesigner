using System.Text.Json;
using Microsoft.JSInterop;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Share.All;
using soft.square.net.Module.ContentDesigner.Studio;
using static soft.square.net.Module.ContentDesigner.ModuleTexts;

namespace soft.square.net.Module.ContentDesigner.Pages;

/// <summary>
/// The new studio's layouts beyond the user's own current one (new studio layout plan, S5): the tenant's defaults per
/// workspace (<see cref="TenantLayouts"/>, read once per visit and again on Reset), the user's named layouts
/// (<see cref="NamedLayouts"/>) and the host the Layout manager pane reaches (<see cref="StudioLayoutHost"/>).
/// The layout a workspace opens with: the user's saved one, else the tenant's default, else the built-in one
/// (<see cref="LayoutPrecedence"/>); the merge on load then adds the panes the layout lacks and drops the ones not offered.
/// </summary>
public partial class Studio
{
    private TenantLayouts? _tenantStore;
    private NamedLayouts? _namedStore;

    private TenantLayouts TenantStore => _tenantStore ??= new TenantLayouts(() => Api);

    private NamedLayouts Named => _namedStore ??= new NamedLayouts(Preferences);

    private async Task LoadTenantDefaultsAsync() => _tenantDefaults ??= await TenantStore.ListAsync();

    private TenantLayout? TenantDefaultOf(string workspace) => _tenantDefaults?.FirstOrDefault(d => d.Workspace == workspace);

    /// <summary>The layout the dock starts from when nothing is saved for the user: the tenant's default, else the built-in one.</summary>
    private static JsonElement InitialLayout(TenantLayout? tenant, IReadOnlyList<PlacedPane> placed) =>
        JsonSerializer.Deserialize<JsonElement>(LayoutPrecedence.Initial(tenant, JsonSerializer.Serialize(StudioWorkspaces.DefaultLayout(placed))));

    private void PublishLayoutHost(string workspace, StudioGrants grants, IReadOnlyList<ShellContribution> all)
    {
        if (_session is not { } session) return;
        _layoutHost ??= new StudioLayoutHost
        {
            CurrentLayout = CurrentLayoutAsync,
            CatalogFor = id => StudioWorkspaces.Catalog(id, _allPanes, _grants),
            Reload = ReloadTenantAsync
        };
        _allPanes = all;
        _layoutHost.Workspace = workspace;
        _layoutHost.Grants = grants;
        StudioLayoutHosts.Register(session.PostId, _layoutHost);
    }

    private IReadOnlyList<ShellContribution> _allPanes = [];

    private void ReleaseLayoutHost()
    {
        if (_session is { } session && _layoutHost is { } host) StudioLayoutHosts.Remove(session.PostId, host);
    }

    private async Task<string?> CurrentLayoutAsync()
    {
        if (_dock is null || _mobile) return null; // a phone's one-pane layout is never a layout to keep
        try { return await _dock.InvokeAsync<string>("serialize"); }
        catch (JSException) { return null; }
        catch (Exception e) when (e is JSDisconnectedException or ObjectDisposedException) { return null; }
    }

    /// <summary>The tenant's defaults changed (the Layout manager): read them again; the dock is mounted again when the panes offered changed.</summary>
    private async Task ReloadTenantAsync()
    {
        _tenantDefaults = null;
        await MountNewDockAsync();
    }

    // ───────────── named layouts ─────────────

    private async Task RefreshNamedLayoutsAsync() => _namedLayouts = await Named.ListAsync(_workspace);

    /// <summary>«احفظ التخطيط باسم…»: the dock as it is now, under a name, for this workspace.</summary>
    private async Task SaveLayoutAsAsync(string name)
    {
        if (await CurrentLayoutAsync() is not { } layout) return;
        var result = await Named.SaveAsync(_workspace, name, layout);
        await MudTail.ToastAsync(result switch
        {
            NamedLayouts.SaveResult.Saved => L["The layout «{0}» is saved.", NamedLayouts.Clean(name) ?? name],
            NamedLayouts.SaveResult.BadName => L["A layout name is 1 to 40 characters."],
            NamedLayouts.SaveResult.TooMany => L["You can keep {0} named layouts per workspace: delete one first.", NamedLayouts.MaxNames],
            NamedLayouts.SaveResult.TooLarge => L["This layout is larger than 16 KiB and cannot be kept."],
            NamedLayouts.SaveResult.ActingAs => L["Layouts are not saved while you act as another member."],
            _ => L["The layout was not saved."]
        }, result == NamedLayouts.SaveResult.Saved ? "success" : "error");
        await RefreshNamedLayoutsAsync();
        StateHasChanged();
    }

    /// <summary>A named layout becomes the workspace's layout now; the merge adds the panes it lacks and drops the ones not offered.</summary>
    private async Task ApplyNamedLayoutAsync(string name)
    {
        if (await Named.LoadAsync(_workspace, name) is not { } layout) return;
        var workspace = _workspace;
        _layouts ??= new StudioLayoutStore(Preferences);
        await _layouts.ResetAsync(workspace); // a keep still waiting must not overwrite it
        await _layouts.SaveAsync(layout, workspace);
        await WriteStoredAsync(StorageKey(workspace), layout);
        _mountedKey = null;
        await MountNewDockAsync();
    }

    private async Task DeleteNamedLayoutAsync(string name)
    {
        var result = await Named.TryDeleteAsync(_workspace, name);
        if (result != NamedLayouts.DeleteResult.Deleted)
            await MudTail.ToastAsync(result == NamedLayouts.DeleteResult.ActingAs
                ? L["Layouts are not saved while you act as another member."]
                : L["The layout was not deleted."], "error");
        await RefreshNamedLayoutsAsync();
        StateHasChanged();
    }

    /// <summary>The Layout manager pane is only in the Admin workspace (S7 D8): from another one the user, if allowed, goes to Admin first.</summary>
    private async Task OpenLayoutManagerAsync()
    {
        if (PaneOf("layouts") is null && _grants.ManageLayouts && _workspace != StudioWorkspaces.Admin) await SetWorkspaceAsync(StudioWorkspaces.Admin);
        await ShowPaneAsync("layouts");
    }
}
