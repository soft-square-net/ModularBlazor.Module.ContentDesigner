using System.Text.RegularExpressions;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>Whether a rich text value holds markup (an element tag), so the canvas shows it formatted (HtmlBlockView).</summary>
public static partial class CanvasHtml
{
    public static bool HasMarkup(string? text) => text is not null && Tag().IsMatch(text);

    [GeneratedRegex(@"</?[a-zA-Z][a-zA-Z0-9]*(\s[^<>]*)?/?>")]
    private static partial Regex Tag();
}
