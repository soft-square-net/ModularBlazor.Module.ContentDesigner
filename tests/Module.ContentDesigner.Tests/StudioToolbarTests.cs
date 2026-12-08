using System.Text.RegularExpressions;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// The studio toolbar's icon buttons: what a screen reader says (aria-label) is the name the tooltip (title) starts with,
/// so a sighted user and a screen-reader user hear the same name for each button.
/// </summary>
public partial class StudioToolbarTests
{
    private static string StudioSource()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "src", "Module.ContentDesigner", "Pages", "Studio.razor");
            if (File.Exists(file)) return File.ReadAllText(file);
        }
        throw new InvalidOperationException("src/Module.ContentDesigner/Pages/Studio.razor was not found above the test binaries.");
    }

    /// <summary>The part of an element's markup from <paramref name="attribute"/>= to the next attribute or line end.</summary>
    private static string Segment(string element, string attribute)
    {
        var start = element.IndexOf($" {attribute}=\"", StringComparison.Ordinal);
        if (start < 0) return "";
        var rest = element[(start + attribute.Length + 3)..];
        var end = rest.Length;
        foreach (var stop in new[] { " title=\"", " aria-label=\"", " disabled=\"", " @onclick=\"", " href=\"", "\n" })
        {
            var at = rest.IndexOf(stop, StringComparison.Ordinal);
            if (at >= 0 && at < end) end = at;
        }
        return rest[..end];
    }

    private static List<string> Texts(string segment) =>
        LocalizedText().Matches(segment).Select(m => Regex.Unescape(m.Groups[1].Value)).ToList();

    [Fact]
    public void Every_icon_buttons_screen_reader_name_begins_its_tooltip()
    {
        var elements = ElementStart().Split(StudioSource()).Where(e => e.Contains("cd-icon-button", StringComparison.Ordinal)).ToList();
        elements.Count.ShouldBeGreaterThan(8);

        var mismatches = new List<string>();
        foreach (var element in elements)
        {
            var labels = Texts(Segment(element, "aria-label"));
            var tips = Texts(Segment(element, "title"));
            labels.ShouldNotBeEmpty($"An icon button has no localized aria-label: {element[..Math.Min(160, element.Length)]}");
            tips.ShouldNotBeEmpty($"An icon button has no localized tooltip: {element[..Math.Min(160, element.Length)]}");
            foreach (var label in labels.Where(l => !tips.Any(t => t.StartsWith(l, StringComparison.Ordinal))))
                mismatches.Add($"aria-label \"{label}\" vs tooltip {string.Join(" / ", tips.Select(t => $"\"{t}\""))}");
        }
        mismatches.ShouldBeEmpty();
    }

    [GeneratedRegex(@"(?=<(?:button|a)\b)")]
    private static partial Regex ElementStart();

    [GeneratedRegex(@"L\[""((?:[^""\\]|\\.)*)""\]")]
    private static partial Regex LocalizedText();
}
