using System.Text.Json;
using soft.square.net.ContentDesigner.Rendering.Model;

namespace soft.square.net.ContentDesigner.Rendering;

/// <summary>
/// The distinct web pages a design publishes (independent views, phase V2), and which one each web view is served:
/// <list type="bullet">
/// <item><see cref="Responsive"/>: Mobile, Tablet and Desktop share one tree (the same regions in the same parents, and
/// every part in the same region), which is always so when Tablet and Desktop are Linked to Mobile. They merge into
/// today's one responsive page (<see cref="ResponsiveMerge.Merge"/>), so a design migrated to schema 2 publishes the same
/// bytes as before.</item>
/// <item>Otherwise one page per distinct arrangement, named after the first web view (Mobile, Tablet, Desktop) that
/// shows it: <c>mobile</c> always, then <c>tablet</c> and <c>desktop</c> when theirs differs. A view Linked to another
/// (or with the very same arrangement) is served that view's page.</item>
/// </list>
/// AMP is a page of its own on its own route, whatever the web views do, and is never one of these.
/// </summary>
public static class DesignOutputs
{
    public const string Responsive = "responsive";
    public const string Mobile = "mobile";
    public const string Tablet = "tablet";
    public const string Desktop = "desktop";

    /// <summary>The web views, base first.</summary>
    public static IReadOnlyList<string> WebViews { get; } = [Mobile, Tablet, Desktop];

    /// <summary>Whether a view a caller asks for is a web view (<c>mobile</c>, <c>tablet</c> or <c>desktop</c>, any case).</summary>
    public static bool IsWebView(string? view) => view is not null && WebViews.Contains(view.ToLowerInvariant());

    /// <summary>The distinct web pages: <c>[responsive]</c>, or the web views whose page differs, base first.</summary>
    public static IReadOnlyList<string> Of(RenderDesign design) =>
        SharesOneTree(design) ? [Responsive] : [.. WebViews.Select(v => OutputOf(design, v)).Distinct()];

    /// <summary>The page a web view is served: <see cref="Responsive"/>, or the first web view with the same arrangement.</summary>
    public static string OutputOf(RenderDesign design, string view)
    {
        if (SharesOneTree(design)) return Responsive;
        var shown = Fingerprint(design.Web(view) ?? design.Mobile);
        return WebViews.First(v => Fingerprint(design.Web(v)!) == shown);
    }

    /// <summary>The header value of <see cref="Of"/>: the outputs joined by commas (<c>responsive</c>, <c>mobile,desktop</c>).</summary>
    public static string Header(IReadOnlyList<string> outputs) => string.Join(',', outputs);

    /// <summary>
    /// Whether the web views can merge into one responsive page: the tree (regions by parent, parts by region) is the
    /// same in all three. Order, hidden, span, tokens, displays and node overrides may differ per view.
    /// </summary>
    public static bool SharesOneTree(RenderDesign design)
    {
        var mobile = Tree(design.Mobile);
        return Tree(design.Tablet) == mobile && Tree(design.Desktop) == mobile;
    }

    private static string Tree(RenderView view) =>
        string.Join('\n', view.Regions.Select(r => "r:" + r.Id + "<" + (r.ParentId ?? "")).Order(StringComparer.Ordinal)) + "\n--\n"
        + string.Join('\n', view.Placements.Select(p => "p:" + p.Part + "<" + p.RegionId).Order(StringComparer.Ordinal));

    /// <summary>Everything a view's page shows, as text: two views with the same one render the same page.</summary>
    private static string Fingerprint(RenderView view) => JsonSerializer.Serialize(view, FingerprintJson);

    private static readonly JsonSerializerOptions FingerprintJson = new() { WriteIndented = false };
}
