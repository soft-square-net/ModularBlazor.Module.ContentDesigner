using System.Net;
using System.Text.RegularExpressions;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// Trial: the post's workflow run, shown by Elsa Studio's instance viewer in a MudTail window. Until a project stores
/// its run's id, the id comes from the studio's address (?workflowRun=...), and without it there is no button. The frame
/// signs in by itself as the read-only viewer client (viewer=1); no token is handed to it.
/// </summary>
public static partial class WorkflowRunViewer
{
    private const string Parameter = "workflowRun=";

    /// <summary>The run id the page's address names, or null: letters, digits and dashes only.</summary>
    public static string? RunInAddress(string uri) =>
        new Uri(uri).Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(pair => pair.StartsWith(Parameter, StringComparison.Ordinal)) is { } found &&
        RunId().IsMatch(found[Parameter.Length..])
            ? found[Parameter.Length..]
            : null;

    /// <summary>The viewer's address behind the gateway.</summary>
    public static Uri Address(Uri gateway, string tenant, string run) =>
        new(gateway, $"studio/elsa/workflows/instances/{Uri.EscapeDataString(run)}/view" +
            $"?tenant={Uri.EscapeDataString(tenant)}&viewer=1");

    /// <summary>The window's body.</summary>
    public static string Frame(Uri address, string title) =>
        $"<iframe src=\"{WebUtility.HtmlEncode(address.AbsoluteUri)}\" title=\"{WebUtility.HtmlEncode(title)}\" " +
        "style=\"width:100%;height:100%;border:0;display:block\" referrerpolicy=\"strict-origin-when-cross-origin\"></iframe>";

    [GeneratedRegex(@"\A[A-Za-z0-9-]{1,64}\z")]
    private static partial Regex RunId();
}
