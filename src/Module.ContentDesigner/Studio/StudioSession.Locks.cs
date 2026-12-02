using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// The locks of the post's contents, which Content keeps for the contents a workflow run works on. While another holds a
/// content's lock, the studio shows who and until when, and the content is read only. Editing a content's text takes the
/// caller's lock, and typing keeps it (Content ends a lock after a while without activity). Looking at a content takes
/// nothing, and a lock that was lost is never taken again by typing: only by starting to edit. Content refuses a change
/// under another's lock whatever the studio shows.
/// </summary>
public sealed partial class StudioSession
{
    private const string ContentPartPrefix = "content:";

    /// <summary>How long typing waits before it keeps the lock again.</summary>
    public static readonly TimeSpan LockRefreshEvery = TimeSpan.FromMinutes(1);

    private DateTimeOffset _lockKept;
    private bool _locking;

    /// <summary>The time now; tests move it.</summary>
    internal Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

    /// <summary>The lock that holds a content now (an expired one holds nothing), or null.</summary>
    public WorkspaceLock? LockOf(string contentId) =>
        ContentOf(contentId)?.Lock is { } held && held.ExpiresAt > Now() ? held : null;

    /// <summary>The lock of someone else that keeps a part (<c>content:{id}</c>) read only now, or null.</summary>
    public WorkspaceLock? LockedByOther(string? part) =>
        ContentIdOf(part) is { } id && LockOf(id) is { Mine: false } held ? held : null;

    /// <summary>
    /// The caller starts editing a part: for a content, takes (or keeps) their lock. When someone else holds it, the post
    /// is read again and they are told who and until when.
    /// </summary>
    public async Task StartTextEditAsync(string? part)
    {
        if (ContentIdOf(part) is not { } id || ContentOf(id) is null || !CanEditText(part!)) return;
        await LockAsync(id, refresh: false);
    }

    /// <summary>The caller types in a part: keeps the lock they hold on it, at most once every <see cref="LockRefreshEvery"/>.</summary>
    public async Task KeepTextLockAsync(string? part)
    {
        if (Locked || ContentIdOf(part) is not { } id || LockOf(id) is not { Mine: true } || Now() - _lockKept < LockRefreshEvery) return;
        await LockAsync(id, refresh: true);
    }

    private async Task LockAsync(string contentId, bool refresh)
    {
        if (_locking) return;
        _locking = true;
        _lockKept = Now();
        try
        {
            var answer = await _api().LockContentAsync(PostId, contentId, new ContentLockCall { Refresh = refresh });
            if (ContentOf(contentId) is not { } content) return;
            content.Lock = answer.Lock is { } held
                ? new WorkspaceLock { HolderId = held.HolderId, HolderName = content.Lock?.HolderName, ExpiresAt = held.ExpiresAt, Mine = held.Mine }
                : null;
            Notify();
        }
        catch (ContentDesignerApiException e) when (e.StatusCode == 409)
        {
            // Someone else holds it, or the caller's own lock is gone: the post says which.
            await ReloadPostAsync();
            await _toast(LockedByOther(ContentPartPrefix + contentId) is { } other
                ? StudioText.Lock(other)
                : L["You no longer hold the lock of this content."], "warning");
        }
        catch (ContentDesignerApiException e) when (e.StatusCode == 403)
        {
            // Not theirs to edit now: the save says why, if they try.
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            await _toast(_describe(e), "error");
        }
        finally
        {
            _locking = false;
        }
    }

    /// <summary>What of the locks decides which parts are editable now.</summary>
    private string LockState() =>
        Workspace is null ? "" : string.Join(',', Workspace.Contents.Where(c => LockedByOther(ContentPartPrefix + c.ContentId) is not null)
            .Select(c => c.ContentId));

    private WorkspaceContent? ContentOf(string contentId) =>
        Workspace?.Contents.FirstOrDefault(c => string.Equals(c.ContentId, contentId, StringComparison.OrdinalIgnoreCase));

    private static string? ContentIdOf(string? part) =>
        part is not null && part.StartsWith(ContentPartPrefix, StringComparison.Ordinal) ? part[ContentPartPrefix.Length..] : null;
}
