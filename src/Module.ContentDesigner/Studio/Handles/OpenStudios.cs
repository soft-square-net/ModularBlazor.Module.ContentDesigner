namespace soft.square.net.Module.ContentDesigner.Studio.Handles;

/// <summary>
/// The studio handles open in this browser tab. Until the host provides <see cref="IStudioHandles"/> (Platform
/// 0.x-preview.21 or later), the module keeps the list itself; the studio page registers its session's handle here.
/// </summary>
public static class OpenStudios
{
    public static IStudioHandles Handles { get; } = new StudioHandleRegistry();
}
