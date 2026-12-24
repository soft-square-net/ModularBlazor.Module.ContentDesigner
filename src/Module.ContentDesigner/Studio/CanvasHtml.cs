using System.Text.RegularExpressions;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>Whether a rich text value holds markup (an element tag), so the canvas shows it formatted (HtmlBlockView).</summary>
public static partial class CanvasHtml
{
    public static bool HasMarkup(string? text) => text is not null && Tag().IsMatch(text);

    /// <summary>The words of a value: rich text without its tags and entities, on one line; plain text as it is.</summary>
    public static string PlainText(string text) => string.Join(' ',
        (HasMarkup(text) ? System.Net.WebUtility.HtmlDecode(Tag().Replace(text, " ")) : text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    [GeneratedRegex(@"</?[a-zA-Z][a-zA-Z0-9]*(\s[^<>]*)?/?>")]
    private static partial Regex Tag();
}
