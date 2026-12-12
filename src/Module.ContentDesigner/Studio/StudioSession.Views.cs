using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Studio;

// The view commands (independent views, V1): fork, link and re-sync, run by the server. Each saves the unsaved edits first
// and takes the server's answer as one change: one revision, and one undo step (the draft before it goes on the undo
// stack, as for a template). The view tabs (ViewTabs: the mode, the base, the menu) and the re-sync window
// (Module.ContentDesigner/resync-view) call them (V4).
public sealed partial class StudioSession
{
    private IReadOnlySet<string> _baseChanged = new HashSet<string>(StringComparer.Ordinal);
    private int? _baseCheckedAt;

    /// <summary>Properties' scope (studio design v1): false, a change is this view's (and the views Linked to it); true, every view's.</summary>
    public bool PropertiesForAllViews { get; private set; }

    public void SetPropertiesScope(bool allViews)
    {
        if (PropertiesForAllViews == allViews) return;
        PropertiesForAllViews = allViews;
        Notify();
    }

    /// <summary>Whether <paramref name="view"/> follows another view live (Linked).</summary>
    public bool IsLinked(string view) => Views?[view].LinkedTo is not null;

    /// <summary>The view <paramref name="view"/> follows (Linked) or was copied from (Own); null for the view the others start from.</summary>
    public string? BaseOf(string view) => Views?[view] is not { } design ? null : design.LinkedTo ?? design.Base;

    /// <summary>
    /// The Own views whose base changed since they were copied (their base version is not the base's version now), as the
    /// server compared the saved draft. Read by <see cref="RefreshBaseChangesAsync"/>; empty until then.
    /// </summary>
    public IReadOnlySet<string> BaseChanged => _baseChanged;

    /// <summary>
    /// Asks the server, for each Own view with a base, whether its base changed since the copy (the re-sync dot on its tab).
    /// Once per saved version of the design; quiet: a view it cannot compare shows no dot.
    /// </summary>
    public async Task RefreshBaseChangesAsync(bool force = false)
    {
        if (Design is not { } design || Saved is not { } saved || (!force && _baseCheckedAt == design.Version)) return;
        _baseCheckedAt = design.Version;
        var changed = new HashSet<string>(StringComparer.Ordinal);
        var api = _api();
        foreach (var view in Studio.Views.All.Where(v => saved[v] is { Mode: DView.Own, Base: not null }))
        {
            try
            {
                if ((await api.CompareViewWithBaseAsync(PostId, Studio.Views.Device(view))).UpToDate == false) changed.Add(view);
            }
            catch (Exception e) when (e is ContentDesignerApiException or HttpRequestException or System.Text.Json.JsonException) { }
        }
        if (Design?.Version != design.Version) return; // a newer design came meanwhile: its own refresh says
        _baseChanged = changed;
        Notify();
    }

    /// <summary>The views <paramref name="view"/> may be linked to: the others offered, but none that follows it (a loop).</summary>
    public IReadOnlyList<string> LinkTargets(string view) =>
        Views is null ? [] : [.. OfferedViews.Where(v => v != view && !ReachOf(view).Contains(v))];

    /// <summary>The views an Own <paramref name="view"/> may be copied from again («انسخ من…»): as <see cref="LinkTargets"/>.</summary>
    public IReadOnlyList<string> ForkSources(string view) => LinkTargets(view);

    /// <summary>The views an edit of <paramref name="view"/> (default: the current one) reaches: it and the views Linked to it.</summary>
    public IReadOnlyList<string> ReachOf(string? view = null) =>
        Views is null ? [] : DesignEditor.Reach(Views, view ?? View);

    /// <summary>
    /// Fork («نسخ مستقل»): <paramref name="view"/> gets its own copy of what <paramref name="from"/> shows (null: the view it
    /// is Linked to), remembering that base and its version.
    /// </summary>
    public async Task<bool> ForkViewAsync(string view, string? from = null)
    {
        if (Locked || !CanViews || !await SavedFirstAsync()) return false;
        return await RunAsync(async api =>
        {
            var design = await api.ForkViewAsync(PostId, Studio.Views.Device(view), new ForkRequest
            {
                Version = Design!.Version,
                From = from is null ? null : WebApi.Modules.ContentDesigner.Client.From.Of(Studio.Views.Kind(from))
            });
            TakeDesign(design, clearHistory: false);
            await _toast(L["The {0} view has its own design now.", Studio.Views.Label(view)], "success");
            RaiseSaved();
        });
    }

    /// <summary>Link («ربط»): <paramref name="view"/> drops its own copy and follows <paramref name="base"/>; the views Linked to it follow along.</summary>
    public async Task<bool> LinkViewAsync(string view, string @base)
    {
        if (Locked || !CanViews || !await SavedFirstAsync()) return false;
        return await RunAsync(async api =>
        {
            var design = await api.LinkViewAsync(PostId, Studio.Views.Device(view), new LinkRequest { Version = Design!.Version, Base = Studio.Views.Kind(@base) });
            TakeDesign(design, clearHistory: false);
            await _toast(L["The {0} view follows the {1} view now.", Studio.Views.Label(view), Studio.Views.Label(@base)], "success");
            RaiseSaved();
        });
    }

    /// <summary>
    /// The 3-way comparison of an Own view with its base (base then, base now, the view): the base's changes a re-sync can
    /// apply, by id. Null when it could not be read (the error is in <see cref="Error"/>). Compares the saved draft.
    /// </summary>
    public async Task<ViewResync?> CompareWithBaseAsync(string view)
    {
        ViewResync? result = null;
        if (!await SavedFirstAsync()) return null;
        await RunAsync(async api => result = await api.CompareViewWithBaseAsync(PostId, Studio.Views.Device(view)), toast: false);
        return result;
    }

    /// <summary>
    /// Re-sync («مزامنة مع الأساس»): the Own view takes the base's changes named (their ids from
    /// <see cref="CompareWithBaseAsync"/>; null: every one without a conflict) and the base's version now.
    /// </summary>
    public async Task<bool> ResyncViewAsync(string view, IReadOnlyList<string>? changes)
    {
        if (Locked || !CanViews || !await SavedFirstAsync()) return false;
        return await RunAsync(async api =>
        {
            var design = await api.ResyncViewAsync(PostId, Studio.Views.Device(view), new ResyncRequest
            {
                Version = Design!.Version,
                Changes = changes is null ? null : [.. changes]
            });
            TakeDesign(design, clearHistory: false);
            await _toast(L["The {0} view is re-synced with its base.", Studio.Views.Label(view)], "success");
            RaiseSaved();
        });
    }
}
