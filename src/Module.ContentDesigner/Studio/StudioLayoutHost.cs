namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// What the new studio's page lets its Layout manager pane reach (new studio layout plan, S5): the workspace it shows, the
/// dock's layout now, the panes a workspace offers, and a way to open the studio again after the tenant's defaults changed.
/// The page registers one per open post (<see cref="StudioLayoutHosts"/>); the pane is a separate component and never
/// reads the page itself.
/// </summary>
public sealed class StudioLayoutHost
{
    public string Workspace { get; set; } = StudioWorkspaces.Editor;
    public StudioGrants Grants { get; set; } = new(false, true, true, true, false);

    /// <summary>The dock's layout as JSON now, or null when there is no dock.</summary>
    public Func<Task<string?>> CurrentLayout { get; init; } = () => Task.FromResult<string?>(null);

    /// <summary>The panes a workspace offers this user (before the tenant's hidden list), in catalog order.</summary>
    public Func<string, IReadOnlyList<PlacedPane>> CatalogFor { get; init; } = _ => [];

    /// <summary>Mounts the dock again (the tenant's defaults changed).</summary>
    public Func<Task> Reload { get; init; } = () => Task.CompletedTask;
}

public static class StudioLayoutHosts
{
    private static readonly Dictionary<int, StudioLayoutHost> Hosts = [];

    public static void Register(int postId, StudioLayoutHost host) => Hosts[postId] = host;

    public static void Remove(int postId, StudioLayoutHost host)
    {
        if (Hosts.TryGetValue(postId, out var current) && ReferenceEquals(current, host)) Hosts.Remove(postId);
    }

    public static StudioLayoutHost? Find(int postId) => Hosts.GetValueOrDefault(postId);
}
