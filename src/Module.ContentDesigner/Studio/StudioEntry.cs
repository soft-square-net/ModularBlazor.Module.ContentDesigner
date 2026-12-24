namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// What the page that opened the new studio asked for, in the address: <c>?workspace=writer&amp;returnTo=contents/desk</c>.
/// <see cref="Workspace"/> opens for this visit (when the user's rights offer it) and does not change the one they last
/// picked; <see cref="ReturnTo"/> is where the title bar's back arrow goes instead of the designs list. Only a path of this
/// app is followed, so the link cannot leave it.
/// </summary>
public sealed record StudioEntry(string? Workspace, string? ReturnTo)
{
    public const string WorkspaceKey = "workspace", ReturnToKey = "returnTo";

    public const int MaxReturnLength = 300;

    public static StudioEntry Of(Uri address)
    {
        string? workspace = null, returnTo = null;
        foreach (var part in address.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var at = part.IndexOf('=', StringComparison.Ordinal);
            if (at < 0) continue;
            var value = Uri.UnescapeDataString(part[(at + 1)..].Replace('+', ' '));
            if (part[..at] == WorkspaceKey) workspace ??= value;
            else if (part[..at] == ReturnToKey) returnTo ??= value;
        }
        return new(StudioWorkspaces.All.FirstOrDefault(w => string.Equals(w, workspace, StringComparison.OrdinalIgnoreCase)), PathOfTheApp(returnTo));
    }

    /// <summary>A relative path of the app, or null: no scheme, no host, no backslash, space or control character.</summary>
    private static string? PathOfTheApp(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > MaxReturnLength || path.Any(c => char.IsControl(c) || c is '\\' or ' ')) return null;
        if (path.StartsWith("//", StringComparison.Ordinal) || path.Contains("://", StringComparison.Ordinal)) return null;
        return path.TrimStart('/').Split('/', '?', '#')[0].Contains(':', StringComparison.Ordinal) ? null : path;
    }
}
