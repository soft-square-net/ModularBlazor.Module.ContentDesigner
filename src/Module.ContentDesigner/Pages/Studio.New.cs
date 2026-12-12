using Microsoft.AspNetCore.Components;
using System.Text.Json;
using Microsoft.JSInterop;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.Preferences;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Share.All;
using soft.square.net.Module.ContentDesigner.Panels;
using soft.square.net.Module.ContentDesigner.Studio;
using static soft.square.net.Module.ContentDesigner.ModuleTexts;

namespace soft.square.net.Module.ContentDesigner.Pages;

/// <summary>
/// The new studio's shell (new studio layout plan, S3): everything the page does only on /contentdesigner/studio-new/{postId}.
/// One dock level: Canvas and Outputs are document tabs and Properties, Blocks and Structure are panes beside every other
/// pane (the nested Designer dock is the classic route's). The workspace (StudioWorkspaces) is picked from the user's
/// grants once the post's rights are known; its panes are the ones the user may use (a pane they may not is not offered, and
/// the merge on load does not bring it back); its layout is kept per user under <c>studio.layout/{workspace}</c>. The
/// toolbar, Ctrl+K and the shortcuts are built from one command list (<see cref="BuildCommands"/>). Later phases add panes
/// in <see cref="StudioWorkspaces"/> (S4: the Writer's layout; S5: the All views document and the Layout manager pane) and
/// commands here, without touching the classic code in Studio.razor.
/// </summary>
public partial class Studio
{
    /// <summary>The browser's copy of a workspace's layout (the offline fallback of the saved one).</summary>
    private static string StorageKey(string workspace) => $"contentdesigner.studio.layout/{workspace}";

    private string _workspace = StudioWorkspaces.Editor;
    private string? _lastDesign; // the Workbench workspace the Designer side of the switch goes back to
    private string? _workspaceChoice;
    private StudioGrants _grants = new(false, true, true, true, false);
    private IReadOnlyList<PlacedPane> _placed = [];
    private string? _mountedKey;
    private bool _hostReady;
    private bool _paletteOpen;
    private int _toolbarWidth = 1440;
    private HashSet<string>? _knownPanes; // D7: the pane ids the layout was saved with
    private bool _widthKnown;
    private bool _mobile;
    private bool _writerShell; // the Writer screen (no dock) is what shows
    private string _writerTab = WriterTabs.Write;
    private DeskSubmit? _deskRoute;
    private DeskPost? _desk; // where the post stands with the desk; null until Content said (then no Send button)
    private bool _sending;
    private IJSObjectReference? _shell;
    private int _problemAt = -1;

    private ToolbarFit _fit = new([.. ToolbarFolding.Order], [], true);

    // S5: the tenant's defaults, the user's named layouts and what the Layout manager pane reaches (Studio.New.Layouts.cs).
    private IReadOnlyList<TenantLayout>? _tenantDefaults;
    private IReadOnlyList<string> _namedLayouts = [];
    private StudioLayoutHost? _layoutHost;

    // ───────────── mounting ─────────────

    /// <summary>
    /// Mounts the new studio's dock once the page is rendered and the post's rights are known (the workspace follows from
    /// them); again when the workspace, the rights, the language or the panes on offer change.
    /// </summary>
    private async Task MountNewDockAsync()
    {
        // One mount at a time (S7 D4): the page, the rights, the width and a hot reload can each ask for a mount while another
        // is still awaiting, and two overlapping mounts each made a dock in the one host (a second copy of the studio).
        await _mounting.WaitAsync();
        try { await MountNewDockCoreAsync(); }
        finally { _mounting.Release(); }
    }

    private readonly SemaphoreSlim _mounting = new(1, 1);

    private async Task MountNewDockCoreAsync()
    {
        if (_disposed || !_hostReady || _session is not { RightsKnown: true, OpenFailure: StudioOpenFailure.None } session) return;
        var grants = StudioGrants.Of(session.Rights);
        var all = Panels.For(StudioKeys.Studio, [StudioKeys.Post]).Concat(Panels.For(StudioKeys.Designer, [StudioKeys.Post])).Concat(Panels.For(StudioKeys.Writer, [StudioKeys.Post]))
            .Concat(Panels.For(StudioKeys.StudioNew, [StudioKeys.Post]))
            .DistinctBy(p => p.Id).ToList();
        _grants = grants;
        var remembered = _workspaceChoice ?? await ReadWorkspaceAsync();
        var workspace = _workspace = StudioWorkspaces.Pick(grants, remembered);
        await LoadTenantDefaultsAsync();
        var tenant = TenantDefaultOf(workspace);
        session.SetWriterWorkspace(workspace == StudioWorkspaces.Writer); // the Writer's layout is the designer's: shown read only
        var placed = _placed = LayoutPrecedence.Offered(StudioWorkspaces.Catalog(workspace, all, grants), tenant);
        PublishLayoutHost(workspace, grants, all);
        await RefreshNamedLayoutsAsync();
        await LucideIcons.EnsureAsync(MudTail, placed.Select(p => p.Pane.Icon).Concat(CommandIcons));

        if (!_widthKnown) await MeasureWidthAsync();
        var mobile = _mobile = ToolbarFolding.IsMobile(_toolbarWidth);
        if (workspace == StudioWorkspaces.Writer)
        {
            // Design v1: the Writer has its own screen (Panels/WriterShell), not a dock layout.
            await MudTailInterop.DisposeHandleAsync(_dock);
            _dock = null;
            _mountedKey = null;
            _noPanels = false;
            _writerShell = true;
            await AttachShellAsync();
            StateHasChanged();
            _ = InvokeAsync(ReadDeskAsync); // the screen does not wait for it
            return;
        }
        if (_writerShell)
        {
            _writerShell = false;
            StateHasChanged(); // the dock's host shows again before the dock measures it
        }
        var key = workspace + (mobile ? "|mobile|" : "|") + System.Globalization.CultureInfo.CurrentUICulture.Name + "|" + string.Join('|', placed.Select(p => p.Pane.Id + "@" + p.Place));
        _noPanels = placed.Count == 0;
        if (key == _mountedKey && _dock is not null)
        {
            StateHasChanged();
            return;
        }
        _mountedKey = key;
        await MudTailInterop.DisposeHandleAsync(_dock);
        _dock = null;
        if (placed.Count == 0)
        {
            StateHasChanged();
            return;
        }

        var definitions = placed.Select(p => new
        {
            key = p.Pane.Id,
            title = p.Pane.LocalTitle,
            icon = LucideIcons.Svg(p.Pane.Icon),
            document = p.Pane.Document,
            component = StudioPanels.RootComponent,
        }).ToList();
        _self ??= DotNetObjectReference.Create(this);
        if (mobile)
        {
            // A phone (W2): one pane at a time, built fresh each time; the user's desktop layout is neither read nor written.
            var mobileKey = StorageKey(workspace) + "/mobile";
            try { await JS.InvokeVoidAsync("localStorage.removeItem", mobileKey); }
            catch (JSException) { }
            _dock = await MudTail.CreateAsync("dock", _host, new
            {
                storageKey = mobileKey,
                layout = JsonSerializer.Deserialize<JsonElement>(JsonSerializer.Serialize(StudioWorkspaces.MobileLayout(placed))),
                definitions
            }, _self);
            await AttachShellAsync();
            StateHasChanged();
            return;
        }
        var storageKey = StorageKey(workspace);
        // The user's layout on the server wins over the one this browser kept (the browser's copy is the offline fallback).
        _layouts ??= new StudioLayoutStore(Preferences);
        _knownPanes = null;
        var keptByUser = false;
        if (await _layouts.LoadAsync(workspace) is { } kept)
        {
            _knownPanes = DockLayouts.KnownOf(kept) is { } list ? [.. list] : null;
            keptByUser = true;
            await WriteStoredAsync(storageKey, kept);
        }
        await DockLayouts.RetitleSavedAsync(JS, storageKey, placed.ToDictionary(p => p.Pane.Id, p => p.Pane.LocalTitle, StringComparer.Ordinal));
        _dock = await MudTail.CreateAsync("dock", _host, new { storageKey, layout = InitialLayout(tenant, placed), definitions }, _self);
        var catalog = StudioWorkspaces.MergeCatalog(placed);
        await MergeLayoutAsync(catalog);
        // The panes offered now are the known ones from here on: a pane closed later stays closed, a pane offered later is new.
        _knownPanes ??= new HashSet<string>(StringComparer.Ordinal);
        var newlyKnown = catalog.Count(p => _knownPanes.Add(p.Key));
        // Written back only for a user who has a layout of their own: a copy of the tenant's default would stop following it.
        if (newlyKnown > 0 && keptByUser && await CurrentLayoutAsync() is { } now) _layouts.Changed(DockLayouts.WithKnown(now, _knownPanes), workspace);
        await AttachShellAsync();
        StateHasChanged();
    }

    /// <summary>The studio's width before the dock is made, so a phone never flashes the desktop dock.</summary>
    private async Task MeasureWidthAsync()
    {
        try
        {
            _toolbarWidth = await JS.InvokeAsync<int>("contentDesigner.shell.measure", _root);
            _widthKnown = true;
        }
        catch (JSException) { } // the helper is not loaded: the default width stands
    }

    private async Task WriteStoredAsync(string key, string layout)
    {
        try { await JS.InvokeVoidAsync("localStorage.setItem", key, layout); }
        catch (JSException) { } // no storage: the dock starts from the default
    }

    /// <summary>The merge on load: panes on offer the saved layout lacks are added to their area, saved panes no longer offered (or not allowed) are dropped.</summary>
    private async Task MergeLayoutAsync(IReadOnlyList<LayoutPane> catalog)
    {
        if (_dock is null) return;
        try
        {
            if (DockLayouts.Merge(await _dock.InvokeAsync<string>("serialize"), catalog, _knownPanes).Json is { } merged)
                await _dock.InvokeVoidAsync("load", merged);
        }
        catch (JSException) { }
        catch (Exception e) when (e is JSDisconnectedException or ObjectDisposedException) { }
    }

    /// <summary>The tab's own memory of the workspace pick, used only while the preference write is refused (acting as another member).</summary>
    private const string ActingPickKey = "contentdesigner.studio.workspace.acting";

    /// <summary>
    /// The acting pick's storage key, per person (S8). The key used to be one for the tab, so a pick made while acting as one
    /// member was read back as another's (or the admin's own) after the next Act-as or after ending it, and an older pick of
    /// the account's own preference seemed to win over the last one.
    /// </summary>
    private async Task<string> ActingKeyAsync()
    {
        try
        {
            if (Authentication is { } auth && (await auth).User is { } user)
            {
                var id = user.FindFirst("sub")?.Value ?? user.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? user.Identity?.Name;
                if (!string.IsNullOrEmpty(id)) return StudioWorkspaces.ActingKey(ActingPickKey, id);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException) { }
        return ActingPickKey;
    }

    private async Task<string?> ReadWorkspaceAsync()
    {
        try
        {
            if (await JS.InvokeAsync<string?>("sessionStorage.getItem", await ActingKeyAsync()) is { Length: > 0 } acting) return acting;
        }
        catch (JSException) { }
        if (Preferences is not { } preferences) return null;
        try { return await preferences.GetAsync<string>(StudioChoice.Module, StudioWorkspaces.PreferenceKey); }
        catch (Exception e) when (e is not OperationCanceledException) { return null; }
    }

    /// <summary>
    /// Keeps the pick in the user's preferences. While acting as another member (Impersonation) the platform refuses writes to
    /// their settings by design (403: the actor must not change them), so the pick is kept for the tab in sessionStorage instead
    /// (S7 P1): it survives a reload and goes with the tab, and the person's own preferences stay as they were.
    /// </summary>
    private async Task WriteWorkspaceAsync(string workspace)
    {
        var kept = false;
        if (Preferences is { } preferences)
        {
            try
            {
                await preferences.SetAsync(StudioChoice.Module, StudioWorkspaces.PreferenceKey, workspace);
                kept = true;
            }
            catch (Exception e) when (e is not OperationCanceledException) { }
        }
        try
        {
            var actingKey = await ActingKeyAsync();
            if (kept) await JS.InvokeVoidAsync("sessionStorage.removeItem", actingKey);
            else await JS.InvokeVoidAsync("sessionStorage.setItem", actingKey, workspace);
        }
        catch (JSException) { } // the choice still holds for this visit
    }

    /// <summary>The post's rights changed (a shift ended, a grant came): a different set of panes may be offered.</summary>
    private void RemountOnRightsChange()
    {
        if (!IsNew || _hostReady is false || _session is not { RightsKnown: true } session) return;
        if (StudioGrants.Of(session.Rights) != _grants) _ = InvokeAsync(MountNewDockAsync);
    }

    // ───────────── workspaces and layout ─────────────

    /// <summary>Where the switch's Designer side goes: the Workbench workspace in use, or the last one, else the highest the user has.</summary>
    private string DesignWorkspace =>
        _workspace != StudioWorkspaces.Writer ? _workspace
        : _lastDesign is { } last && StudioWorkspaces.Offered(_grants).Contains(last) ? last
        : StudioWorkspaces.Highest(_grants);

    private async Task SetWorkspaceAsync(string workspace)
    {
        if (!StudioWorkspaces.Offered(_grants).Contains(workspace) || workspace == _workspace) return;
        if (_layouts is not null) await _layouts.FlushAsync(); // the layout of the one we leave is kept first
        if (_workspace != StudioWorkspaces.Writer) _lastDesign = _workspace;
        _workspaceChoice = workspace;
        await WriteWorkspaceAsync(workspace);
        await MountNewDockAsync();
    }

    /// <summary>Back to the workspace's built-in layout (saving it as a tenant default is the Layout manager's, S5).</summary>
    private async Task ResetNewLayoutAsync()
    {
        var workspace = _workspace;
        // The dock writes its layout to storage when it is disposed: it goes first, or that write undoes the removal below (S7 R1).
        await MudTailInterop.DisposeHandleAsync(_dock);
        _dock = null;
        try { await JS.InvokeVoidAsync("localStorage.removeItem", StorageKey(workspace)); }
        catch (JSException) { }
        if (_layouts is not null) await _layouts.ResetAsync(workspace);
        await DesignerPanel.RequestResetAsync();
        _tenantDefaults = null; // the tenant's default as it is now, else the built-in layout
        _mountedKey = null;
        await MountNewDockAsync();
    }

    /// <summary>The dock's events: its layout changed, so it is kept for the user, a second later, under the workspace it belongs to.</summary>
    [JSInvokable]
    public Task OnMudEvent(string name, JsonElement payload)
    {
        if (IsNew && !_mobile && name == "layout" && payload.ValueKind == JsonValueKind.String && payload.GetString() is { } layout)
            _layouts?.Changed(_knownPanes is { } known ? DockLayouts.WithKnown(layout, known) : layout, _workspace);
        return Task.CompletedTask;
    }

    private async Task ShowPaneAsync(string idOrLocal)
    {
        if (_writerShell)
        {
            if (WriterTabs.Of(idOrLocal) is { } tab) await InvokeAsync(() => SetWriterTab(tab));
            return;
        }
        var pane = _placed.Select(p => p.Pane).FirstOrDefault(p => p.Id == idOrLocal || StudioWorkspaces.LocalId(p.Id) == idOrLocal || (idOrLocal == "seo" && SeoPanels.IsSeo(p)));
        if (_dock is null || pane is null) return;
        try { await _dock.InvokeVoidAsync("show", pane.Id); }
        catch (JSException) { }
        catch (Exception e) when (e is JSDisconnectedException or ObjectDisposedException) { }
    }

    // ───────────── send to desk ─────────────

    private DeskSubmit? DeskRoute => _deskRoute ??=
        Services.GetService(typeof(IHttpClientFactory)) is IHttpClientFactory clients ? new DeskSubmit(clients.CreateClient(HttpClientNames.WebApi)) : null;

    private async Task ReadDeskAsync()
    {
        if (_disposed || DeskRoute is not { } route) return;
        var postId = PostId;
        var desk = await route.ReadAsync(postId);
        if (_disposed || PostId != postId) return;
        _desk = desk;
        StateHasChanged();
    }

    /// <summary>Saves what is unsaved, then sends the post (Content's submit): its refusal is shown as it says.</summary>
    private async Task SendToDeskAsync()
    {
        if (_sending || _session is not { } session || DeskRoute is not { } route) return;
        _sending = true;
        StateHasChanged();
        try
        {
            if (session.Dirty)
            {
                await session.SaveAsync();
                if (session.Dirty) return; // the save said why
            }
            // Content's version as it is now: the save and the contents' changes move it.
            if (await route.ReadAsync(session.PostId) is not { } desk)
            {
                await MudTail.ToastAsync(L["The post could not be sent. Try again."], "error");
                return;
            }
            var refusal = await route.SubmitAsync(session.PostId, desk.Version);
            await MudTail.ToastAsync(refusal ?? L["Sent to the desk."].Value, refusal is null ? "success" : "error");
        }
        finally
        {
            _sending = false;
            await ReadDeskAsync();
        }
    }

    private void SetWriterTab(string tab)
    {
        _writerTab = tab;
        StateHasChanged();
    }

    // ───────────── toolbar, commands, Ctrl+K ─────────────

    private static readonly string[] CommandIcons =
    [
        "arrow-left", "undo-2", "redo-2", "rotate-ccw", "library", "circle-check", "file-code-2", "braces", "history", "save", "send",
        "refresh-cw", "eye-off", "workflow", "layout-dashboard", "focus", "maximize", "minimize", "search", "settings-2", "ellipsis",
        "square-dashed", "trash-2", "megaphone", "square-plus", "pencil", "pen-tool",
        "images", "sparkles", "search-check", "message-square", "lock", "plus"
    ];

    private PlacedPane? PaneOf(string local) => _placed.FirstOrDefault(p => StudioWorkspaces.LocalId(p.Pane.Id) == local);

    /// <summary>
    /// The toolbar's commands, by group. The same list is what Ctrl+K searches. A pane the user is not offered has no
    /// command (hidden, not disabled).
    /// </summary>
    private IReadOnlyList<StudioCommand> BuildCommands()
    {
        var s = _session;
        var locked = s?.Locked == true;
        string? Locked() => locked ? L["You may not change this post now."] : null;
        var list = new List<StudioCommand>
        {
            new("designs", ToolbarFolding.Navigate, "arrow-left", L["Designs"], () => { Navigation.NavigateTo("contentdesigner"); return Task.CompletedTask; }, OnToolbar: false),
            new("undo", ToolbarFolding.Edit, "undo-2", L["Undo"], () => { s!.Undo(); return Task.CompletedTask; }, "Ctrl+Z",
                Locked() ?? (s?.CanUndo == true ? null : L["Nothing to undo"])),
            new("redo", ToolbarFolding.Edit, "redo-2", L["Redo"], () => { s!.Redo(); return Task.CompletedTask; }, "Ctrl+Y",
                Locked() ?? (s?.CanRedo == true ? null : L["Nothing to redo"])),
            new("revert", ToolbarFolding.Edit, "rotate-ccw", L["Revert"], () => { s!.Revert(); return Task.CompletedTask; }, null,
                Locked() ?? (s?.Dirty == true ? null : L["No changes since the last save"]), L["Back to the saved design"]),
            new("library", ToolbarFolding.Insert, "library", L["Insert from the library"], () => { s!.ShowLibrary(true); return Task.CompletedTask; }, null,
                Locked() ?? (s?.Views is null ? L["Opening the post…"] : null), L["Templates"], Labeled: true),
            new("hidden", ToolbarFolding.View, "eye", L["Hidden"], () => { s!.SetShowHidden(s.ShowHidden == false); return Task.CompletedTask; }, null,
                s is null ? L["Opening the post…"] : null, null, s?.ShowHidden ?? true, OnToolbar: false),
            new("check", ToolbarFolding.Check, "circle-check", L["Check"], () => s!.CheckAsync(), null,
                s?.Views is null ? L["Opening the post…"] : s.Checking ? L["Checking…"] : null, L["Problems"], Labeled: true),
        };
        // Insert (design v1): a block or an ad slot comes from its own pane, so the button shows that pane. Not offered, no button.
        foreach (var (local, id, icon, label) in new[] { ("adslots", "insert-adslot", "megaphone", L["Ad slot"].Value), ("toolbox", "insert-block", "square-plus", L["Block"].Value) })
            if (PaneOf(local) is { } insert)
                list.Insert(list.FindIndex(c => c.Id == "library"), new(id, ToolbarFolding.Insert, icon, label, () => ShowPaneAsync(insert.Pane.Id), null,
                    Locked(), null, Labeled: true));
        foreach (var (local, group, label) in new[] { ("output", ToolbarFolding.Check, L["Output"].Value), ("jsonld", ToolbarFolding.Check, L["JSON-LD"].Value), ("history", ToolbarFolding.Publish, L["History"].Value) })
            if (PaneOf(local) is { } placed)
                list.Add(new(placed.Pane.Id, group, placed.Pane.Icon, label, () => ShowPaneAsync(placed.Pane.Id)));
        list.Add(new("save", ToolbarFolding.Publish, "save", L["Save"], () => s!.SaveAsync(), "Ctrl+S",
            s?.Dirty == true ? (s.Busy ? L["Saving…"] : null) : L["Nothing to save"], null, false, s?.Dirty == true, true, true));
        if (s?.Design?.Published is null)
            list.Add(new("publish", ToolbarFolding.Publish, "send", L["Publish"], () => s!.PublishAsync(), null,
                s?.Design is null || s.Busy || !s.CanPublishNow ? (PublishHint ?? RightHint ?? L["Opening the post…"]) : null, Labeled: true));
        else
        {
            list.Add(new("publish", ToolbarFolding.Publish, "refresh-cw", L["Publish again"], () => s.PublishAsync(), null,
                s.Busy || !s.CanPublishNow ? (PublishHint ?? RightHint) : null, Labeled: true));
            list.Add(new("unpublish", ToolbarFolding.Publish, "eye-off", L["Unpublish"], () => s.UnpublishAsync(), null, s.Busy || !s.CanPublish ? RightHint : null));
        }
        if (_writerShell && _desk is { CanSubmit: true })
            list.Add(new("send-desk", ToolbarFolding.Publish, "send", L["Send to desk"], SendToDeskAsync, null,
                _sending || s?.Busy == true ? L["Sending…"] : null, null, Labeled: true));
        if (_viewer is not null)
            list.Add(new("workflow-run", ToolbarFolding.Publish, "workflow", L["Workflow"], ShowWorkflowAsync, null, null, L["Where the post's workflow run is now (read only)"]));
        list.Add(new("focus", ToolbarFolding.Window, "focus", _focus ? L["Exit focus"] : L["Fill the window"], () => SetFocusAsync(!_focus),
            "Ctrl+Shift+F", null, null, _focus));
        list.Add(new("fullscreen", ToolbarFolding.Window, _fullscreen ? "minimize" : "maximize", _fullscreen ? L["Exit full screen"] : L["Full screen"],
            ToggleFullscreenAsync, "F11", null, null, _fullscreen));
        list.Add(new("search", ToolbarFolding.Window, "search", L["Commands"], () => { OpenPalette(); return Task.CompletedTask; }, "Ctrl+K"));
        return list;
    }

    /// <summary>Everything Ctrl+K lists: the toolbar's commands, the workspaces on offer, Reset layout and the panes on offer.</summary>
    private IReadOnlyList<SearchItem> BuildSearchItems(IReadOnlyList<StudioCommand> commands)
    {
        var items = commands.Where(c => c.Id != "search").Select(c => c.ToSearchItem(StudioToolbar.GroupLabel(c.Group))).ToList();
        foreach (var workspace in StudioWorkspaces.Offered(_grants).Reverse())
        {
            var digit = StudioWorkspaces.All.Count - StudioWorkspaces.All.ToList().IndexOf(workspace);
            items.Add(new("workspace:" + workspace, L["Workspace: {0}", StudioToolbar.WorkspaceName(workspace)], L["Workspace"], "layout-dashboard", "Alt+" + digit,
                workspace, workspace == _workspace ? L["This is the workspace now."] : null));
        }
        if (!_writerShell) items.Add(new("reset-layout", L["Reset layout"], L["Workspace"], "rotate-ccw", "Alt+0", L["The panes back where they started"]));
        items.Add(new("next-problem", L["Next problem"], StudioToolbar.GroupLabel(ToolbarFolding.Check), "circle-alert", "F8", L["Problems"],
            _session?.Problems.Count > 0 ? null : L["No problems."]));
        foreach (var placed in _placed.Where(p => !items.Any(i => i.Id == p.Pane.Id)))
            items.Add(new("pane:" + placed.Pane.Id, placed.Pane.LocalTitle, L["Panes"], placed.Pane.Icon));
        return items;
    }

    private async Task RunSearchItemAsync(SearchItem item, IReadOnlyList<StudioCommand> commands)
    {
        _paletteOpen = false;
        StateHasChanged();
        if (item.Id.StartsWith("workspace:", StringComparison.Ordinal)) await SetWorkspaceAsync(item.Id["workspace:".Length..]);
        else if (item.Id == "reset-layout") await ResetNewLayoutAsync();
        else if (item.Id == "next-problem") await NextProblemAsync();
        else if (item.Id.StartsWith("pane:", StringComparison.Ordinal)) await ShowPaneAsync(item.Id["pane:".Length..]);
        else if (commands.FirstOrDefault(c => c.Id == item.Id) is { Enabled: true } command) await command.Run();
        await FocusRootAsync();
    }

    private async Task FocusRootAsync()
    {
        try { await _root.FocusAsync(preventScroll: true); }
        catch (JSException) { }
    }

    private void OpenPalette()
    {
        _paletteOpen = true;
        StateHasChanged();
    }

    private async Task ClosePaletteAsync()
    {
        _paletteOpen = false;
        await FocusRootAsync();
    }

    /// <summary>F8: selects the part of the next problem (the Problems pane follows the selection), then the next one, round and round.</summary>
    private async Task NextProblemAsync()
    {
        if (_session is not { } session) return;
        var problems = session.Problems;
        if (problems.Count == 0)
        {
            await MudTail.ToastAsync(L["No problems."], "info");
            return;
        }
        for (var step = 1; step <= problems.Count; step++)
        {
            var at = (_problemAt + step) % problems.Count;
            if (ProblemTargets.Of(problems[at], session.Views, session.Document) is not { } target) continue;
            _problemAt = at;
            if (target.View is { } view) session.SelectView(view);
            session.Select(target.Id);
            await ShowPaneAsync("problems");
            return;
        }
        await ShowPaneAsync("problems"); // none points at a part: the list itself is the answer
    }

    // ───────────── keys and width (js/module.js: contentDesigner.shell) ─────────────

    private async Task AttachShellAsync()
    {
        if (_shell is not null) return;
        try
        {
            _self ??= DotNetObjectReference.Create(this);
            _shell = await JS.InvokeAsync<IJSObjectReference>("contentDesigner.shell.attach", _root, _self);
        }
        catch (JSException) { } // the helper is not loaded: the buttons still work
    }

    /// <summary>The studio's width changed (ResizeObserver): the toolbar labels and folds again.</summary>
    [JSInvokable]
    public void OnShellWidth(int width)
    {
        if (width == _toolbarWidth) return;
        _toolbarWidth = width;
        _widthKnown = true;
        if (_writerShell) _mobile = ToolbarFolding.IsMobile(width);
        // Crossing the phone width changes the dock (one pane at a time), not only the toolbar.
        InvokeAsync(() => ToolbarFolding.IsMobile(width) != _mobile && _dock is not null ? MountNewDockAsync() : Task.CompletedTask);
        InvokeAsync(StateHasChanged);
    }

    /// <summary>A shortcut of the new studio: Ctrl+K, Alt+1…4 (workspaces), Alt+0 (reset layout), F8 (next problem).</summary>
    [JSInvokable]
    public Task OnShortcut(string name)
    {
        if (!IsNew) return Task.CompletedTask;
        return InvokeAsync(async () =>
        {
            if (name == "palette") OpenPalette();
            else if (name == "reset") await ResetNewLayoutAsync();
            else if (name == "next-problem") await NextProblemAsync();
            else if (name.StartsWith("workspace:", StringComparison.Ordinal) && int.TryParse(name["workspace:".Length..], out var digit)
                && StudioWorkspaces.ByShortcut(digit, _grants) is { } workspace) await SetWorkspaceAsync(workspace);
        });
    }

    private ToolbarFit FitFor(IReadOnlyList<StudioCommand> commands)
    {
        int Count(string group) => commands.Count(c => c.Group == group && c.OnToolbar);
        int Labeled(string group) => commands.Count(c => c.Group == group && c.OnToolbar && c.Labeled);
        // The Navigate group carries the title and tags, View the view tabs (they scroll, so the estimate is their minimum) and the options button, Window the Layout menu.
        var groups = new List<ToolbarGroup>
        {
            new(ToolbarFolding.Navigate, Count(ToolbarFolding.Navigate)),
            new(ToolbarFolding.Edit, Count(ToolbarFolding.Edit)),
            new(ToolbarFolding.Insert, Count(ToolbarFolding.Insert), 0, Labeled(ToolbarFolding.Insert)),
            new(ToolbarFolding.View, Count(ToolbarFolding.View) + 1, _toolbarWidth >= ToolbarFolding.GroupLabelsFrom ? 360 : 250), // the view tabs: named when there is room, else icons; the strip scrolls if still short
            new(ToolbarFolding.Check, Count(ToolbarFolding.Check), 0, Labeled(ToolbarFolding.Check)),
            new(ToolbarFolding.Publish, Count(ToolbarFolding.Publish), 0, Labeled(ToolbarFolding.Publish)),
            new(ToolbarFolding.Window, Count(ToolbarFolding.Window) + 1, 0, 1), // the Layout menu names the workspace
        };
        return ToolbarFolding.Fit(groups.Where(g => g.Buttons > 0).ToList(), _toolbarWidth);
    }

    private async Task DisposeShellAsync()
    {
        await MudTailInterop.DisposeHandleAsync(_shell);
        _shell = null;
    }
}
