using System.Globalization;
using System.Net;
using System.Text;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

/// <summary>Why a value is not typed now, by its field's rules.</summary>
public enum RuleLock
{
    /// <summary>It is calculated from the field's other values (<c>formula</c>).</summary>
    Calculated,

    /// <summary>Its condition for showing does not hold (<c>visibleWhen</c>).</summary>
    Hidden,

    /// <summary>It shows, but its condition for changing it does not hold (<c>enabledWhen</c>).</summary>
    Locked
}

/// <summary>
/// Whether a value of a field is an input now, by DynamicFields' value rules. Its editor form applies them itself; this
/// is for what the studio edits without that form (text in place on the canvas). Conditions mean what they mean in
/// DynamicFields (its <c>docs/field-rules.md</c> and <c>ValueLogic</c>): a hidden value reads as empty to them and a
/// yes/no nobody ticked is no. Formulas are not worked out here: a condition on a calculated value reads the result
/// DynamicFields' editor saved with the values.
/// </summary>
public static class FieldRules
{
    /// <summary>
    /// What keeps the value <paramref name="key"/> of <paramref name="field"/> from being typed while the field's values
    /// are <paramref name="values"/> (a content's, or a post's own); null when nothing does.
    /// </summary>
    public static RuleLock? LockOf(FieldVersionInfo field, string key, JsonElement values)
    {
        var byKey = new Dictionary<string, FieldValueInfo>(StringComparer.Ordinal);
        foreach (var value in field.Values) byKey.TryAdd(value.Key, value);
        if (!byKey.TryGetValue(key, out var subject) || subject.Rules is not { } rules) return null;
        if (rules.Formula is not null) return RuleLock.Calculated;

        var read = new Reading(byKey, values);
        if (!read.Shows(subject)) return RuleLock.Hidden;
        return rules.EnabledWhen is { } editable && !read.Holds(editable) ? RuleLock.Locked : null;
    }

    /// <summary>One field's values as its conditions read them.</summary>
    private sealed class Reading(Dictionary<string, FieldValueInfo> byKey, JsonElement values)
    {
        private readonly Dictionary<string, bool> _shows = new(StringComparer.Ordinal);
        private readonly HashSet<string> _asking = new(StringComparer.Ordinal);

        public bool Shows(FieldValueInfo value)
        {
            if (value.Rules?.VisibleWhen is not { } shown) return true;
            if (_shows.TryGetValue(value.Key, out var known)) return known;
            // Rules that go round in a circle are not published; should some arrive, the circle is cut where it closes.
            if (!_asking.Add(value.Key)) return true;
            var shows = Holds(shown);
            _asking.Remove(value.Key);
            return _shows[value.Key] = shows;
        }

        public bool Holds(FieldCondition condition)
        {
            var tests = condition.Tests ?? [];
            if (tests.Count == 0) return true;
            return string.Equals(condition.Match, "Any", StringComparison.OrdinalIgnoreCase) ? tests.Any(Passes) : tests.All(Passes);
        }

        private bool Passes(FieldTest test)
        {
            if (test?.Key is null || !byKey.TryGetValue(test.Key, out var subject)) return false;
            var items = Items(subject, Shows(subject) ? Raw(values, test.Key) : null);
            var operands = test.To ?? [];
            bool Asks(string op) => string.Equals(test.Op, op, StringComparison.OrdinalIgnoreCase);
            bool IsOneOf() => items.Any(i => operands.Any(o => Equal(subject.Kind, i, o)));

            if (Asks("IsSet")) return items.Count > 0;
            if (Asks("IsEmpty")) return items.Count == 0;
            if (Asks("Is")) return IsOneOf();
            if (Asks("IsNot")) return !IsOneOf();
            if (Asks("Contains"))
                return !subject.Multiple && subject.Kind is "Text" or "RichText" or "Url"
                    ? items.Any(i => operands.Any(o => o is { Length: > 0 } && i.Contains(o.Trim(), StringComparison.OrdinalIgnoreCase)))
                    : IsOneOf();

            if (items.Count == 0 || operands.Count == 0 || Order(subject.Kind, items[0], operands[0]) is not { } order) return false;
            return (Asks("GreaterThan") && order > 0) || (Asks("AtLeast") && order >= 0)
                || (Asks("LessThan") && order < 0) || (Asks("AtMost") && order <= 0);
        }
    }

    /// <summary>A value as the texts its tests compare: a list's items, a lookup item's key, rich text without its markup.</summary>
    private static List<string> Items(FieldValueInfo value, JsonElement? json)
    {
        var items = new List<string>();
        if (json is not { } present)
        {
            if (value is { Kind: "Boolean", Multiple: false }) items.Add("false");
            return items;
        }
        if (present.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in present.EnumerateArray())
                if (!IsBlank(item)) items.Add(Scalar(value.Kind, item));
        }
        else items.Add(Scalar(value.Kind, present));
        return items;
    }

    private static string Scalar(string kind, JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => kind == "RichText" ? PlainText(value.GetString() ?? "") : (value.GetString() ?? "").Trim(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Object when value.TryGetProperty("key", out var key) && key.ValueKind == JsonValueKind.String => key.GetString()!,
        _ => value.GetRawText()
    };

    private static bool Equal(string kind, string value, string? operand)
    {
        var other = (operand ?? "").Trim();
        return kind switch
        {
            "Integer" or "Decimal" or "Date" or "DateTime" =>
                Order(kind, value, other) is { } order ? order == 0 : string.Equals(value, other, StringComparison.Ordinal),
            "Boolean" or "Text" or "RichText" or "Url" or "Choice" => string.Equals(value.Trim(), other, StringComparison.OrdinalIgnoreCase),
            _ => string.Equals(value, other, StringComparison.Ordinal)
        };
    }

    /// <summary>How a number or a date stands to an operand: negative, zero or positive; null when they do not compare.</summary>
    private static int? Order(string kind, string value, string operand)
    {
        switch (kind)
        {
            case "Integer" or "Decimal":
                return Number(value) is { } a && Number(operand) is { } b ? a.CompareTo(b) : null;
            case "Date":
                return Date(value) is { } c && Date(operand) is { } d ? c.CompareTo(d) : null;
            case "DateTime":
                if (Moment(value) is not { } moment) return null;
                if (Date(operand) is { } day) return DateOnly.FromDateTime(moment.DateTime).CompareTo(day);
                return Moment(operand) is { } other ? moment.CompareTo(other) : null;
            default:
                return null;
        }
    }

    private static decimal? Number(string? text) =>
        decimal.TryParse(text?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static DateOnly? Date(string? text) =>
        DateOnly.TryParseExact(text?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    private static DateTimeOffset? Moment(string? text) =>
        text is { Length: > 10 } && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var m) ? m : null;

    /// <summary>The value as it is stored; null when there is none or it is empty.</summary>
    private static JsonElement? Raw(JsonElement values, string key) =>
        values.ValueKind == JsonValueKind.Object && values.TryGetProperty(key, out var value) && !IsBlank(value) ? value : null;

    private static bool IsBlank(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Undefined or JsonValueKind.Null => true,
        JsonValueKind.String => string.IsNullOrWhiteSpace(value.GetString()),
        JsonValueKind.Array => value.EnumerateArray().All(IsBlank),
        _ => false
    };

    private static readonly HashSet<string> BlockTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "br", "div", "li", "ul", "ol", "h1", "h2", "h3", "h4", "h5", "h6", "blockquote", "td", "th", "tr", "table", "hr", "figure", "figcaption", "pre"
    };

    /// <summary>Rich text without its markup, one space where a paragraph or a line ended.</summary>
    private static string PlainText(string html)
    {
        if (html.IndexOf('<') < 0 && html.IndexOf('&') < 0) return html.Trim();
        var text = new StringBuilder(html.Length);
        for (var i = 0; i < html.Length; i++)
        {
            if (html[i] != '<')
            {
                text.Append(html[i]);
                continue;
            }
            var end = html.IndexOf('>', i);
            if (end < 0) break;
            var name = html[(i + 1)..end].TrimStart('/').Split([' ', '/', '\t', '\r', '\n'], 2)[0];
            if (BlockTags.Contains(name)) text.Append(' ');
            i = end;
        }
        return string.Join(' ', WebUtility.HtmlDecode(text.ToString()).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
