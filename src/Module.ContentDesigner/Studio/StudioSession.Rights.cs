using System.Text.Json;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// The caller's rights on the post's design, which a shift opens and closes. Without the right to arrange, the studio is
/// read only. When the right goes while the studio is open (the live topic is revoked, or the server answers 403 after it
/// allowed), the shift ended: unsaved work is kept aside in the browser, and when the right returns the studio opens up
/// again and does the save it still owes.
/// </summary>
public sealed partial class StudioSession
{
    private bool _suspended;
    private bool _hadRights;
    private bool _lost;

    public PostRightsDto? Rights { get; private set; }

    // The new studio permissions (new studio layout plan, S1), on this post. Null from the server (an older one) leaves the
    // command on: the server checks every one of them again.

    /// <summary>The caller may add and remove regions and blocks (<c>contentdesigner.structure</c>); moving what is there is arranging.</summary>
    public bool CanStructure => Rights?.CanStructure != false;

    /// <summary>The caller may fork, link and re-sync views (<c>contentdesigner.views</c>).</summary>
    public bool CanViews => Rights?.CanViews != false;

    /// <summary>
    /// Whether the caller holds a permission that some block template asks for (<c>ads.place</c> for an ad slot) on this post.
    /// True while the server has not said (an older one): it checks every save.
    /// </summary>
    public bool HoldsBlockPermission(string permission) => Rights?.BlockPermissions is not { } held || held.Contains(permission);

    /// <summary>The caller may see the generated output: HTML, JSON-LD, formats (<c>contentdesigner.source</c>).</summary>
    public bool CanSource => Rights?.CanSource != false;

    /// <summary>
    /// Asked before a change that adds or removes a region or block: true (and a toast) when the caller lacks
    /// <c>contentdesigner.structure</c>, so the change is not made.
    /// </summary>
    public bool StructureRefused()
    {
        if (CanStructure) return false;
        _ = _toast(L["You may not add or remove blocks here (contentdesigner.structure)."], "warning");
        return true;
    }

    /// <summary>
    /// Delete on a part (the canvas, Structure): hides it in this view, or removes an empty region. A refusal (read only, no
    /// structure right, no <c>ads.place</c> for an ad) says why in a toast and changes nothing.
    /// </summary>
    public bool DeleteSelected(string id)
    {
        if (StructureRefused()) return false;
        var view = View;
        var done = Edit(v => DesignEditor.Delete(v, view, id));
        if (Current is { } current && !DesignEditor.Exists(current, id)) Select(null);
        return done;
    }

    /// <summary>True while the design may not be changed (or, after a revoke, until the server says it may).</summary>
    public bool Locked => _suspended || Rights is { CanArrange: false };

    /// <summary>The right went while the studio was open: "your shift ended".</summary>
    public bool ShiftEnded => Locked && (_suspended || _lost);

    /// <summary>
    /// What the caller may do to a content's rich text now: <c>none</c>, <c>basic</c> (words, bold, italic, underline) or
    /// <c>full</c> (links, headings, lists and quotes too). Read again with the rights. <c>full</c> when nobody said (an
    /// older Content): Content still checks every save.
    /// </summary>
    public string RichTextOf(string contentId) =>
        Rights?.RichText is { } levels && levels.TryGetValue(contentId, out var level) ? level : "full";

    /// <summary>Why the caller may not change a content's rich text at all (no rich text right on it); null when they may.</summary>
    public string? RichTextRefusal(string contentId) =>
        RichTextOf(contentId) == "none" ? L["You may not change rich text here."].Value : null;

    /// <summary>The caller's right to publish or take down the design now.</summary>
    public bool CanPublish => !Locked && Rights?.CanPublish != false;

    /// <summary>The newsroom workflow's say on publishing; null when nobody was asked (or an older server).</summary>
    public PublishGateDto? Publishing => Rights?.Publishing;

    /// <summary>
    /// Whether what the server says about the rights (and <see cref="Publishing"/>) is in: they came, the workspace came
    /// without any (an older server), or opening failed. Until then a null <see cref="Publishing"/> means "not asked yet",
    /// not "nobody was asked", so whatever depends on it (the Workflow pane asking NewsRoom) waits.
    /// </summary>
    public bool RightsKnown => Rights is not null || Workspace is { Rights: null } || Error is not null;

    /// <summary>Publishing needs the right and the workflow's leave; taking a design down needs only the right.</summary>
    public bool CanPublishNow => CanPublish && Publishing?.Allows != false;

    /// <summary>A save was asked for and refused: it is done when the right returns.</summary>
    public bool SavePending { get; private set; }

    /// <summary>True when the unsaved work is also in the browser's storage, so closing the page keeps it.</summary>
    public bool DraftKept { get; private set; }

    /// <summary>A kept copy that was not applied by itself, because the saved design changed since: the user decides.</summary>
    public StoredDraft? OfferedCopy { get; private set; }

    /// <summary>Raised when the right returns, so the studio joins the live topic again.</summary>
    public event Action? RightsReturned;

    private string DraftKey => $"contentdesigner.draft:{_owner}:{Workspace?.Post.PublicId ?? PostId.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    /// <summary>The server revoked something live: lock at once, then ask it what the rights are.</summary>
    public async Task SuspendAsync(CancellationToken ct = default)
    {
        if (!Locked)
        {
            _suspended = true;
            await KeepAsync();
            Notify();
        }
        await VerifyRightsAsync(ct);
    }

    /// <summary>Asks for the rights now. A 403 is an answer (no rights); any other failure leaves things as they are.</summary>
    public async Task VerifyRightsAsync(CancellationToken ct = default)
    {
        PostRightsDto rights;
        try { rights = await _api().GetPostRightsAsync(PostId, ct); }
        catch (ContentDesignerApiException e) when (e.StatusCode == 403)
        {
            rights = new PostRightsDto { PostId = PostId, CanArrange = false, CanPublish = false, Reason = "no-right" };
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return;
        }
        await ApplyRightsAsync(rights);
    }

    private async Task ApplyRightsAsync(PostRightsDto rights)
    {
        var wasLocked = Locked;
        Rights = rights;
        _suspended = false;
        if (rights.CanArrange)
        {
            _hadRights = true;
            _lost = false;
            Notify();
            if (wasLocked) await UnlockedAsync();
        }
        else
        {
            _lost |= _hadRights;
            if (!wasLocked) await KeepAsync();
            LibraryOpen = false;
            Notify();
        }
    }

    private async Task UnlockedAsync()
    {
        RightsReturned?.Invoke();
        if (Design is null)
        {
            await OpenAsync(); // opened without rights on a post that had no design yet
            return;
        }
        if (SavePending && Dirty) await RetrySaveAsync();
        else
        {
            SavePending = false;
            await _toast(Dirty ? L["Your rights are back. Your unsaved work is here: save it when ready."] : L["Your rights are back."], "success");
        }
    }

    private async Task RetrySaveAsync()
    {
        if (Design is null || Views is null) return;
        var edited = Views;
        try
        {
            Design = await _api().SaveDesignAsync(PostId, new SaveRequest { Version = Design.Version, Views = StudioJson.ToApi(edited) });
            Saved = edited;
            SavePending = false;
            await DropKeptAsync();
            await _toast(L["Your rights are back, and your unsaved work is saved."], "success");
            RaiseSaved();
        }
        catch (ContentDesignerApiException e) when (e.StatusCode == 409)
        {
            // Someone saved meanwhile: their design shows, and the kept copy waits for the user's choice.
            var copy = Copy(edited, savePending: false);
            try
            {
                var current = await _api().GetDesignAsync(PostId);
                SavePending = false;
                if (_drafts is not null) DraftKept = await _drafts.SaveAsync(DraftKey, copy);
                OfferedCopy = copy;
                TakeDesign(current, clearHistory: true);
                await _toast(L["The design changed while you were away, so your work is not saved over it. Your copy is kept."], "warning");
            }
            catch (Exception again)
            {
                Error = _describe(again);
                await _toast(Error, "error");
            }
        }
        catch (ContentDesignerApiException e) when (e.StatusCode == 403)
        {
            await VerifyRightsAsync();
        }
        catch (Exception e)
        {
            Error = _describe(e);
            await _toast(Error, "error");
        }
        Notify();
    }

    private StoredDraft Copy(DViews views, bool savePending) =>
        new(Design?.Version ?? 0, JsonSerializer.Serialize(views, StudioJson.Options), savePending, DateTimeOffset.UtcNow);

    private async Task KeepAsync()
    {
        if (_drafts is null || Design is null || Views is null || !Dirty) return;
        DraftKept = await _drafts.SaveAsync(DraftKey, Copy(Views, SavePending));
    }

    private async Task DropKeptAsync()
    {
        if (_drafts is null || OfferedCopy is not null) return;
        await _drafts.RemoveAsync(DraftKey);
        DraftKept = false;
    }

    /// <summary>
    /// Work kept from an earlier visit. It comes back as unsaved edits only when the saved design is still the one it was
    /// made on; otherwise it is offered.
    /// </summary>
    private async Task RestoreKeptAsync()
    {
        if (_drafts is null || Design is null || Saved is null) return;
        if (await _drafts.LoadAsync(DraftKey) is not { } kept) return;
        if (Read(kept) is not { } views || JsonSerializer.Serialize(views, StudioJson.Options) == JsonSerializer.Serialize(Saved, StudioJson.Options))
        {
            await _drafts.RemoveAsync(DraftKey);
            return;
        }
        DraftKept = true;
        if (kept.DesignVersion != Design.Version)
        {
            OfferedCopy = kept;
            Notify();
            return;
        }
        Push(Views!);
        Views = views;
        SavePending = kept.SavePending;
        Notify();
        if (SavePending && !Locked) await RetrySaveAsync();
        else await _toast(L["Your unsaved work from earlier is back."], "info");
    }

    private static DViews? Read(StoredDraft draft)
    {
        try { return JsonSerializer.Deserialize<DViews>(draft.Views, StudioJson.Options) is { } views ? StudioJson.Normalized(views) : null; }
        catch (Exception e) when (e is JsonException or NotSupportedException) { return null; }
    }

    /// <summary>Puts the offered copy in the editor as unsaved edits (undoable): saving it then replaces the saved design.</summary>
    public void RestoreCopy()
    {
        if (Locked || OfferedCopy is not { } copy || Read(copy) is not { } views) return;
        OfferedCopy = null;
        if (!Edit(_ => views)) Notify();
    }

    public async Task DiscardCopyAsync()
    {
        if (OfferedCopy is null) return;
        OfferedCopy = null;
        await DropKeptAsync();
        await KeepAsync();
        Notify();
    }
}
