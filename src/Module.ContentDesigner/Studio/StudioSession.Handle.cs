using soft.square.net.Module.ContentDesigner.Studio.Handles;
using soft.square.net.ModularBlazor.Abstractions.Shell;

namespace soft.square.net.Module.ContentDesigner.Studio;

public sealed partial class StudioSession
{
    private StudioHandle? _handle;

    /// <summary>The session as other modules' panels see it (C1): made on first use, disposed with the session's page.</summary>
    public StudioHandle Handle => _handle ??= new StudioHandle(this);

    /// <summary>The signed-in user, as the page gave them (null: not known).</summary>
    public string? UserId => _owner == "anonymous" ? null : _owner;

    /// <summary>
    /// Tells other modules, through the handle (<see cref="IStudioCommits"/>), that the server accepted a save, publish or
    /// unpublish (<see cref="StudioCommitKinds"/>) of <paramref name="target"/> (<see cref="StudioCommitTargets"/>). Nothing
    /// when no module has asked for the handle.
    /// </summary>
    internal void Commit(string kind, string target, bool republished = false, string? partId = null)
    {
        if (_handle is not { } handle) return;
        long? version = target switch
        {
            StudioCommitTargets.Design => Design?.Version,
            StudioCommitTargets.Values => Workspace?.Post.Version,
            _ => null
        };
        handle.Raise(StudioCommit.Of(handle, kind, target, UserId, version, DateTimeOffset.UtcNow, republished, partId));
    }

    /// <summary>A display (a field's display draft, or its publish) was saved: the page's listeners and other modules are told.</summary>
    private void DisplayWasSaved(string field, string key, string? partId = null)
    {
        DisplaySaved?.Invoke(field, key);
        Commit(StudioCommitKinds.Saved, StudioCommitTargets.Display, partId: partId);
    }

    /// <summary>Says a change made from outside the studio (another module's panel) in the studio's toasts, which are announced.</summary>
    public void Announce(string message) => _ = _toast(message, "info");
}
