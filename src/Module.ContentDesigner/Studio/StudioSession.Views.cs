using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Studio;

// The view commands (independent views, V1): fork, link and re-sync, run by the server. Each saves the unsaved edits first
// and takes the server's answer as one change: one revision, and one undo step (the draft before it goes on the undo
// stack, as for a template). The tabs, the menu and the re-sync window that call them are the Studio's next phase (V4).
public sealed partial class StudioSession
{
    /// <summary>The views an edit of <paramref name="view"/> (default: the current one) reaches: it and the views Linked to it.</summary>
    public IReadOnlyList<string> ReachOf(string? view = null) =>
        Views is null ? [] : DesignEditor.Reach(Views, view ?? View);

    /// <summary>
    /// Fork («نسخ مستقل»): <paramref name="view"/> gets its own copy of what <paramref name="from"/> shows (null: the view it
    /// is Linked to), remembering that base and its version.
    /// </summary>
    public async Task<bool> ForkViewAsync(string view, string? from = null)
    {
        if (Locked || !await SavedFirstAsync()) return false;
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
        if (Locked || !await SavedFirstAsync()) return false;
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
        if (Locked || !await SavedFirstAsync()) return false;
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
