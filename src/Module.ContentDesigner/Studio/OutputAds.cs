using System.Text.RegularExpressions;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// The Outputs pane's «الإعلانات» column: how many ad markers (<c>data-ad-slot … data-ad-kind</c>) the page the server rendered
/// holds, by kind. It reads the rendered page itself, so it is what the output shows (a hidden block is not in it; the AMP page
/// has none until AMP ads exist), the same count the publish event carries as <c>adSlots</c>.
/// </summary>
public static partial class OutputAds
{
    [GeneratedRegex("""<div\b[^>]*\bdata-ad-slot="[^"]*"[^>]*\bdata-ad-kind="(?<kind>[^"]*)""")]
    private static partial Regex Marker();

    /// <summary>The ad markers of a page by kind, in the catalog's order (unknown kinds last); empty for a page with none.</summary>
    public static IReadOnlyList<(string Kind, int Count)> Of(string html)
    {
        if (string.IsNullOrEmpty(html)) return [];
        var order = soft.square.net.ContentDesigner.Rendering.Model.AdSlot.Kinds;
        return [.. Marker().Matches(html).Select(m => m.Groups["kind"].Value).GroupBy(k => k, StringComparer.Ordinal)
            .OrderBy(g => { var i = order.ToList().IndexOf(g.Key); return i < 0 ? int.MaxValue : i; }).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => (g.Key, g.Count()))];
    }

    /// <summary>"٢ · أعلى الصفحة ١، داخل المقال ١" (digits follow the UI language); null when the page has none.</summary>
    public static string? Summary(string html)
    {
        var kinds = Of(html);
        if (kinds.Count == 0) return null;
        var total = StudioDigits.Of(kinds.Sum(k => k.Count));
        var parts = string.Join(L[", "].Value, kinds.Select(k => $"{AdPreviews.KindLabel(k.Kind)} {StudioDigits.Of(k.Count)}"));
        return $"{total} · {parts}";
    }
}
