using soft.square.net.Module.ContentDesigner.Studio.Handles;

namespace soft.square.net.Module.ContentDesigner.Studio;

public sealed partial class StudioSession
{
    private StudioHandle? _handle;

    /// <summary>The session as other modules' panels see it (C1): made on first use, disposed with the session's page.</summary>
    public StudioHandle Handle => _handle ??= new StudioHandle(this);

    /// <summary>Says a change made from outside the studio (another module's panel) in the studio's toasts, which are announced.</summary>
    public void Announce(string message) => _ = _toast(message, "info");
}
