using System.Net;
using System.Text.RegularExpressions;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// Elsa Studio's read-only viewer of one run, in a MudTail window. The frame signs in by itself as the viewer client
/// (<c>viewer=1</c>); no token is handed to it. The button that opens it is shown only where Elsa says this caller may
/// draw this run, but hiding it restricts nothing: what the caller may read is decided by Elsa's API, which does not
/// limit the viewer to one run.
/// </summary>
public static partial class WorkflowRunViewer
{
    /// <summary>The viewer's address behind the gateway, or null for a run id that is not one.</summary>
    public static Uri? Address(Uri gateway, string tenant, string run, string language) =>
        RunId().IsMatch(run)
            ? new(gateway, $"studio/elsa/workflows/instances/{Uri.EscapeDataString(run)}/view" +
                           $"?tenant={Uri.EscapeDataString(tenant)}&viewer=1" +
                           $"&culture={(language.StartsWith("ar", StringComparison.OrdinalIgnoreCase) ? "ar" : "en")}")
            : null;

    /// <summary>The window's body.</summary>
    public static string Frame(Uri address, string title) =>
        $"<iframe src=\"{WebUtility.HtmlEncode(address.AbsoluteUri)}\" title=\"{WebUtility.HtmlEncode(title)}\" " +
        "style=\"width:100%;height:100%;border:0;display:block\" referrerpolicy=\"strict-origin-when-cross-origin\"></iframe>";

    // The same shape Elsa's timeline route takes: nothing that could leave the run's place in the address.
    [GeneratedRegex(@"\A[A-Za-z0-9_:-]{1,128}\z")]
    private static partial Regex RunId();
}
