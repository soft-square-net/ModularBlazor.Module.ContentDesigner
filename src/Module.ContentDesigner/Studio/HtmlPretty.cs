using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// Indents and line-breaks a page for reading in the Studio's output view. Display only: the page the server publishes
/// stays as it is. Text, attributes, and the contents of script, style, pre and textarea are kept as written; the one
/// exception is JSON-LD (script type application/ld+json), which is re-serialized indented (and left unchanged when it
/// is not valid JSON). Block elements start a line; inline ones and text flow in the line they are in.
/// </summary>
public static class HtmlPretty
{
    private const string Indent = "  ";

    private static readonly HashSet<string> Void = new(StringComparer.OrdinalIgnoreCase)
    {
        "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "param", "source", "track", "wbr"
    };

    private static readonly HashSet<string> Inline = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "abbr", "b", "bdi", "bdo", "big", "cite", "code", "data", "del", "dfn", "em", "i", "ins", "kbd", "label", "mark",
        "q", "s", "samp", "small", "span", "strike", "strong", "sub", "sup", "time", "tt", "u", "var"
    };

    private static readonly HashSet<string> Raw = new(StringComparer.OrdinalIgnoreCase) { "script", "style", "textarea", "pre" };

    private enum Kind { Text, Open, Close, Other }

    private readonly record struct Token(Kind Kind, string Text, string Name, bool SelfClosed);

    public static string Format(string html)
    {
        if (string.IsNullOrWhiteSpace(html)) return html;
        try { return new Writer(Tokenize(html)).Run(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return html; }
    }

    /// <summary>JSON-LD indented, with what a script element must not hold (&lt;, &gt;, &amp;, line separators) escaped as the server does.</summary>
    public static string PrettyJsonLd(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
                document.RootElement.WriteTo(writer);
            var text = Encoding.UTF8.GetString(stream.ToArray());
            var safe = new StringBuilder(text.Length);
            foreach (var c in text)
            {
                if (c is '<' or '>' or '&' || c == (char)0x2028 || c == (char)0x2029) safe.Append("\\u").Append(((int)c).ToString("x4"));
                else safe.Append(c);
            }
            return safe.ToString().Replace("\r\n", "\n");
        }
        catch (JsonException) { return json; }
    }

    private static List<Token> Tokenize(string html)
    {
        var tokens = new List<Token>();
        var i = 0;
        while (i < html.Length)
        {
            if (html[i] != '<' || i + 1 >= html.Length)
            {
                var next = html.IndexOf('<', i + 1);
                if (html[i] != '<') next = html.IndexOf('<', i);
                if (next < 0) next = html.Length;
                tokens.Add(new Token(Kind.Text, html[i..next], "", false));
                i = next;
                continue;
            }
            var c = html[i + 1];
            if (html.AsSpan(i).StartsWith("<!--", StringComparison.Ordinal))
            {
                var end = html.IndexOf("-->", i + 4, StringComparison.Ordinal);
                var stop = end < 0 ? html.Length : end + 3;
                tokens.Add(new Token(Kind.Other, html[i..stop], "", false));
                i = stop;
            }
            else if (c == '!' || c == '?')
            {
                var end = html.IndexOf('>', i);
                var stop = end < 0 ? html.Length : end + 1;
                tokens.Add(new Token(Kind.Other, html[i..stop], "", false));
                i = stop;
            }
            else if (c == '/' || char.IsLetter(c))
            {
                var stop = TagEnd(html, i);
                var text = html[i..stop];
                var close = c == '/';
                var nameStart = close ? i + 2 : i + 1;
                var nameEnd = nameStart;
                while (nameEnd < stop && !char.IsWhiteSpace(html[nameEnd]) && html[nameEnd] != '>' && html[nameEnd] != '/') nameEnd++;
                var name = html[nameStart..nameEnd];
                tokens.Add(new Token(close ? Kind.Close : Kind.Open, text, name, !close && text.EndsWith("/>", StringComparison.Ordinal)));
                i = stop;
                if (!close && Raw.Contains(name) && !tokens[^1].SelfClosed)
                {
                    var closing = html.IndexOf("</" + name, i, StringComparison.OrdinalIgnoreCase);
                    var contentEnd = closing < 0 ? html.Length : closing;
                    tokens.Add(new Token(Kind.Text, html[i..contentEnd], "\0raw", false));
                    i = contentEnd;
                }
            }
            else
            {
                tokens.Add(new Token(Kind.Text, "<", "", false));
                i++;
            }
        }
        return tokens;
    }

    /// <summary>The end (exclusive) of the tag starting at <paramref name="start"/>, past quoted attribute values.</summary>
    private static int TagEnd(string html, int start)
    {
        char quote = '\0';
        for (var i = start + 1; i < html.Length; i++)
        {
            var c = html[i];
            if (quote != '\0') { if (c == quote) quote = '\0'; }
            else if (c is '"' or '\'') quote = c;
            else if (c == '>') return i + 1;
        }
        return html.Length;
    }

    private sealed class Writer(List<Token> tokens)
    {
        private readonly StringBuilder _out = new();
        private int _depth;
        private bool _lineOpen;

        public string Run()
        {
            for (var i = 0; i < tokens.Count; i++) i = Step(i);
            return _out.ToString().TrimEnd('\n') + "\n";
        }

        private int Step(int i)
        {
            var token = tokens[i];
            switch (token.Kind)
            {
                case Kind.Text:
                    Text(token.Text);
                    return i;
                case Kind.Other:
                    NewLine();
                    Put(token.Text);
                    NewLine();
                    return i;
                case Kind.Close:
                    if (Inline.Contains(token.Name)) { Put(token.Text); return i; }
                    _depth = Math.Max(0, _depth - 1);
                    NewLine();
                    Put(token.Text);
                    NewLine();
                    return i;
                default:
                    return Open(i);
            }
        }

        private int Open(int i)
        {
            var token = tokens[i];
            var name = token.Name;
            var inline = Inline.Contains(name);
            if (!inline) NewLine();
            Put(token.Text);

            if (Raw.Contains(name) && !token.SelfClosed)
            {
                var content = i + 1 < tokens.Count ? tokens[i + 1].Text : "";
                var hasClose = i + 2 < tokens.Count && tokens[i + 2].Kind == Kind.Close;
                RawContent(token, name, content, hasClose ? tokens[i + 2].Text : "");
                return hasClose ? i + 2 : i + 1;
            }
            if (token.SelfClosed || Void.Contains(name))
            {
                if (!inline) NewLine();
                return i;
            }
            if (inline) return i;

            // A block holding only a short text (a heading, a title, a list item) stays on one line.
            if (i + 2 < tokens.Count && tokens[i + 1].Kind == Kind.Text && tokens[i + 1].Name == ""
                && tokens[i + 2].Kind == Kind.Close && tokens[i + 2].Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                && tokens[i + 1].Text.Trim().Length > 0)
            {
                Put(Collapse(tokens[i + 1].Text).Trim());
                Put(tokens[i + 2].Text);
                NewLine();
                return i + 2;
            }
            _depth++;
            NewLine();
            return i;
        }

        private void RawContent(Token open, string name, string content, string close)
        {
            if (name.Equals("pre", StringComparison.OrdinalIgnoreCase) || name.Equals("textarea", StringComparison.OrdinalIgnoreCase))
            {
                Put(content);
                Put(close);
                NewLine();
                return;
            }
            var body = content.Trim();
            if (body.Length == 0) { Put(close); NewLine(); return; }
            if (name.Equals("script", StringComparison.OrdinalIgnoreCase) && IsJsonLd(open.Text)) body = PrettyJsonLd(body);
            _depth++;
            foreach (var line in body.Replace("\r\n", "\n").Split('\n'))
            {
                NewLine();
                Put(line);
            }
            _depth--;
            NewLine();
            Put(close);
            NewLine();
        }

        private static bool IsJsonLd(string tag) =>
            tag.Contains("ld+json", StringComparison.OrdinalIgnoreCase) && tag.Contains("type", StringComparison.OrdinalIgnoreCase);

        private void Text(string text)
        {
            var trimmed = text.Trim();
            if (trimmed.Length == 0)
            {
                if (_lineOpen && !EndsWithSpace()) _out.Append(' ');
                return;
            }
            var collapsed = Collapse(trimmed);
            if (!_lineOpen) Put(collapsed);
            else
            {
                if (char.IsWhiteSpace(text[0]) && !EndsWithSpace()) _out.Append(' ');
                _out.Append(collapsed);
            }
            if (char.IsWhiteSpace(text[^1])) _out.Append(' ');
        }

        private bool EndsWithSpace() => _out.Length > 0 && (_out[^1] == ' ' || _out[^1] == '\n');

        private void NewLine()
        {
            if (_out.Length == 0) { _lineOpen = false; return; }
            while (_out.Length > 0 && _out[^1] == ' ') _out.Length--;
            if (_out.Length > 0 && _out[^1] != '\n') _out.Append('\n');
            _lineOpen = false;
        }

        private void Put(string text)
        {
            if (!_lineOpen)
            {
                for (var d = 0; d < _depth; d++) _out.Append(Indent);
                _lineOpen = true;
            }
            _out.Append(text);
        }

        private static string Collapse(string text)
        {
            var sb = new StringBuilder(text.Length);
            var space = false;
            foreach (var c in text)
            {
                if (char.IsWhiteSpace(c)) { space = true; continue; }
                if (space && sb.Length > 0) sb.Append(' ');
                space = false;
                sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
