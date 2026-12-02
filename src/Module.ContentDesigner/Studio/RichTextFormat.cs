using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>The formatting the canvas toolbar puts on selected words of a rich text value.</summary>
public enum TextFormat
{
    Bold,
    Italic,
    Link
}

/// <summary>
/// Bold, italic and link on selected words of a rich text value (SEO rollout wave 7a), pure. It edits the <b>content's
/// value</b> (its HTML, DynamicFields' sanitized subset), not the design: the studio saves the result through Content
/// like any other value edit.
/// <para>
/// The value is read as characters, each with the inline marks around it (<c>strong</c>, <c>em</c>, <c>a</c>, and any other
/// inline element), between the block elements (<c>p</c>, lists, quotes, headings, <c>br</c>), which stay where they
/// are. A format toggles: when every selected character already has it, it is taken off them; otherwise it is put on
/// them. Then the HTML is written again, marks opened and closed around runs, so it stays well formed.
/// </para>
/// The selection is a range of the value's text (as the browser's <c>textContent</c> counts it) and the selected text;
/// when the text at that range isn't the selected text (the page shows the value a little differently) the one place
/// the selected text appears is used, and none or several refuse the edit.
/// </summary>
public static partial class RichTextFormat
{
    private static readonly HashSet<string> Blocks = new(StringComparer.OrdinalIgnoreCase)
        { "p", "ul", "ol", "li", "blockquote", "h1", "h2", "h3", "h4", "h5", "h6", "br", "div", "pre", "hr" };

    private static readonly HashSet<string> Void = new(StringComparer.OrdinalIgnoreCase) { "br", "hr" };

    /// <summary>An inline element around a character: its name and its attributes as written.</summary>
    private sealed record Mark(string Name, string Attributes)
    {
        public bool Is(TextFormat format) => format switch
        {
            TextFormat.Bold => Name is "strong" or "b",
            TextFormat.Italic => Name is "em" or "i",
            _ => Name == "a"
        };
    }

    /// <summary>A block tag as written, or one character with its marks.</summary>
    private abstract record Item;

    private sealed record Tag(string Text) : Item;

    private sealed record Char(char Value, IReadOnlyList<Mark> Marks) : Item;

    [GeneratedRegex(@"<(/?)([a-zA-Z][a-zA-Z0-9]*)([^>]*)>")]
    private static partial Regex TagPattern();

    [GeneratedRegex("""^(?:https?://[^\s"<>]+|mailto:[^\s"<>]+|/[^\s"<>]*|#[^\s"<>]*)$""", RegexOptions.IgnoreCase)]
    private static partial Regex LinkPattern();

    /// <summary>Whether a link address is one a rich text value keeps: http(s), mailto, a path on the site or an anchor.</summary>
    public static bool IsLink(string? href) => href is { Length: > 0 and <= 2048 } && LinkPattern().IsMatch(href);

    /// <summary>The value's text, as the browser counts it (tags left out, entities read).</summary>
    public static string TextOf(string html) => string.Concat(Parse(html).OfType<Char>().Select(c => c.Value));

    /// <summary>
    /// Applies a format to the text from <paramref name="start"/> (inclusive) to <paramref name="end"/> (exclusive), checked
    /// against <paramref name="selected"/>; a link needs its <paramref name="href"/> (null takes links off the words).
    /// </summary>
    public static string Apply(string html, int start, int end, string selected, TextFormat format, string? href = null)
    {
        var items = Parse(html);
        var chars = items.OfType<Char>().ToList();
        var text = string.Concat(chars.Select(c => c.Value));
        (start, end) = Locate(text, start, end, selected);
        if (format == TextFormat.Link && href is not null && !IsLink(href))
            throw new EditException(L["A link goes to an address that starts with https://, http://, mailto: or /."]);

        var range = chars.Skip(start).Take(end - start).ToList();
        var all = range.Where(c => !char.IsWhiteSpace(c.Value)).DefaultIfEmpty(range[0]).All(c => c.Marks.Any(m => m.Is(format)));
        var remove = format == TextFormat.Link ? href is null : all;
        var mark = format switch
        {
            TextFormat.Bold => new Mark("strong", ""),
            TextFormat.Italic => new Mark("em", ""),
            _ => new Mark("a", href is null ? "" : $" href=\"{Encode(href)}\"")
        };

        var index = 0;
        var result = new List<Item>(items.Count);
        foreach (var item in items)
        {
            if (item is Char c && index++ is var at && at >= start && at < end)
            {
                var marks = c.Marks.Where(m => !m.Is(format)).ToList();
                if (!remove)
                {
                    if (format == TextFormat.Link) marks.Insert(0, mark); // a link outermost
                    else marks.Add(mark);
                }
                result.Add(c with { Marks = marks });
            }
            else result.Add(item);
        }
        return Write(result);
    }

    /// <summary>Whether every selected character has the format (the toolbar shows the button pressed).</summary>
    public static bool Has(string html, int start, int end, string selected, TextFormat format)
    {
        var chars = Parse(html).OfType<Char>().ToList();
        try
        {
            (start, end) = Locate(string.Concat(chars.Select(c => c.Value)), start, end, selected);
        }
        catch (EditException)
        {
            return false;
        }
        return chars.Skip(start).Take(end - start).Where(c => !char.IsWhiteSpace(c.Value)).All(c => c.Marks.Any(m => m.Is(format)));
    }

    private static (int Start, int End) Locate(string text, int start, int end, string selected)
    {
        if (selected.Length == 0) throw new EditException(L["Select some words first."]);
        if (start >= 0 && end <= text.Length && end - start == selected.Length && string.CompareOrdinal(text, start, selected, 0, selected.Length) == 0)
            return (start, end);
        var first = text.IndexOf(selected, StringComparison.Ordinal);
        if (first < 0 || text.IndexOf(selected, first + 1, StringComparison.Ordinal) >= 0)
            throw new EditException(L["The selected words couldn't be found in the value; format them in Properties."]);
        return (first, first + selected.Length);
    }

    private static List<Item> Parse(string html)
    {
        var items = new List<Item>();
        var open = new List<Mark>();
        var at = 0;
        foreach (Match tag in TagPattern().Matches(html))
        {
            Text(html[at..tag.Index]);
            at = tag.Index + tag.Length;
            var name = tag.Groups[2].Value.ToLowerInvariant();
            var closing = tag.Groups[1].Value == "/";
            if (Blocks.Contains(name))
            {
                items.Add(new Tag(closing ? $"</{name}>" : $"<{name}{tag.Groups[3].Value.TrimEnd('/').TrimEnd()}>"));
                continue;
            }
            if (closing)
            {
                var last = open.FindLastIndex(m => m.Name == name);
                if (last >= 0) open.RemoveAt(last);
            }
            else if (!tag.Groups[3].Value.TrimEnd().EndsWith('/') && !Void.Contains(name))
                open.Add(new Mark(name, tag.Groups[3].Value.TrimEnd()));
        }
        Text(html[at..]);
        return items;

        void Text(string run)
        {
            if (run.Length == 0) return;
            var marks = open.ToList();
            foreach (var c in WebUtility.HtmlDecode(run)) items.Add(new Char(c, marks));
        }
    }

    /// <summary>Encodes what HTML needs encoded (and no more: Arabic stays as it is).</summary>
    private static string Encode(string text) =>
        text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    private static string Write(List<Item> items)
    {
        var html = new StringBuilder();
        var open = new List<Mark>();
        void CloseTo(int keep)
        {
            for (var i = open.Count - 1; i >= keep; i--) html.Append("</").Append(open[i].Name).Append('>');
            open.RemoveRange(keep, open.Count - keep);
        }
        foreach (var item in items)
        {
            switch (item)
            {
                case Tag tag:
                    CloseTo(0);
                    html.Append(tag.Text);
                    break;
                case Char c:
                    var same = 0;
                    while (same < open.Count && same < c.Marks.Count && open[same] == c.Marks[same]) same++;
                    CloseTo(same);
                    foreach (var mark in c.Marks.Skip(same))
                    {
                        html.Append('<').Append(mark.Name).Append(mark.Attributes).Append('>');
                        open.Add(mark);
                    }
                    html.Append(Encode(c.Value.ToString()));
                    break;
            }
        }
        CloseTo(0);
        return html.ToString();
    }
}
