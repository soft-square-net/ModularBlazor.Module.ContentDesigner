using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using soft.square.net.DynamicFields.Rendering.Logic;
using soft.square.net.WebApi.Modules.ContentDesigner.Core;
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
/// is for what the studio is asked to save: text edited in place on the canvas, which never meets that form, and a
/// content's whole values, which may not come from it. Conditions mean what they mean in DynamicFields (its
/// <c>docs/field-rules.md</c> and <c>ValueLogic</c>): a hidden value reads as empty to them and a yes/no nobody ticked is
/// no. A condition on a calculated value reads the result saved with the values; formulas are worked out, with
/// DynamicFields' own engine, to check a result that comes back changed (<see cref="Refused"/>) and for the post's own
/// results when the values are saved in a translation (<see cref="OwnValues"/>).
/// </summary>
public static class FieldRules
{
    /// <summary>
    /// What keeps the value <paramref name="key"/> of <paramref name="field"/> from being typed while the field's values
    /// are <paramref name="values"/> (a content's, or a post's own); null when nothing does.
    /// </summary>
    public static RuleLock? LockOf(FieldVersionInfo field, string key, JsonElement values)
    {
        var byKey = ByKey(field);
        return byKey.TryGetValue(key, out var value) ? LockOf(value, new Reading(byKey, values)) : null;
    }

    private static RuleLock? LockOf(FieldValueInfo value, Reading read)
    {
        if (value.Rules is not { } rules) return null;
        if (!read.Shows(value)) return RuleLock.Hidden;
        if (rules.Formula is not null) return RuleLock.Calculated;
        return rules.EnabledWhen is { } editable && !read.Holds(editable) ? RuleLock.Locked : null;
    }

    private static Dictionary<string, FieldValueInfo> ByKey(FieldVersionInfo field)
    {
        var byKey = new Dictionary<string, FieldValueInfo>(StringComparer.Ordinal);
        foreach (var value in field.Values) byKey.TryAdd(value.Key, value);
        return byKey;
    }

    /// <summary>
    /// The values a save of all of <paramref name="field"/>'s values may not change, each with why; none when the save
    /// may go on. <paramref name="own"/> is what Content holds, <paramref name="shown"/> what the editor was given (the
    /// same, or with the post's translation), <paramref name="sent"/> what it answers, and <paramref name="after"/> the
    /// post's own values as the save would leave them. Conditions are read on those, so a value can be changed in the
    /// save that meets its condition.
    /// <para>
    /// A locked value stays as it is. A hidden one is not set, but may be left out: DynamicFields' editor leaves it out.
    /// So may a locked one that only the translation hides, when the save leaves it as Content has it
    /// (<see cref="OwnValues"/>). A calculated one changes only to what its formula gives for the values sent, which is
    /// what that editor answers (in a translation, worked out from the translated texts, so it may be one that shows only
    /// there). Sent back as it was shown it has not changed, even when it is out of date.
    /// </para>
    /// </summary>
    public static IReadOnlyList<(FieldValueInfo Value, RuleLock Why)> Refused(FieldVersionInfo field, JsonElement own,
        JsonElement shown, JsonElement sent, JsonElement after)
    {
        if (field.Values.All(v => v.Rules is null)) return [];
        var changed = field.Values.Where(v => Differs(v, Raw(shown, v.Key), Raw(sent, v.Key))).ToList();
        if (changed.Count == 0) return [];

        var calculation = changed.Any(v => v.Rules?.Formula is not null) ? Calculation(field, sent) : null;
        bool Recalculated(FieldValueInfo value) => calculation is not null
            ? !Differs(value, calculation.Get(value.Key), Raw(sent, value.Key))
            // With no result to compare with, a new one is taken when there is something it can have been worked out from.
            : field.Values.Any(v => v.Rules?.Formula is null && (changed.Contains(v) || Differs(v, Raw(own, v.Key), Raw(shown, v.Key))));

        var read = new Reading(ByKey(field), after);
        // As the editor read them: the same values, or with the texts of the translation.
        var answered = new Reading(ByKey(field), sent);
        var refused = new List<(FieldValueInfo, RuleLock)>();
        foreach (var value in changed)
        {
            if (LockOf(value, read) is not { } why) continue;
            if (why == RuleLock.Calculated && Recalculated(value)) continue;
            if (why == RuleLock.Hidden && (Raw(sent, value.Key) is null
                || (LockOf(value, answered) == RuleLock.Calculated && Recalculated(value)))) continue;
            if (why == RuleLock.Locked && Raw(sent, value.Key) is null && LockOf(value, answered) == RuleLock.Hidden
                && !Differs(value, Raw(own, value.Key), Raw(after, value.Key))) continue;
            refused.Add((value, why));
        }
        return refused;
    }

    /// <summary>
    /// Completes <paramref name="values"/>, what a save made in a translation leaves of the post's own values once its
    /// texts are split off, and returns the calculated values put in them (<see cref="OwnResults"/>).
    /// <paramref name="own"/>, <paramref name="shown"/> and <paramref name="sent"/> are as for <see cref="Refused"/>.
    /// <para>
    /// DynamicFields' editor leaves out what the field's conditions hide, and reads them on the texts it was given, so a
    /// value can be missing from <paramref name="sent"/> only because the translation hides it. Nobody cleared that one:
    /// it stays as Content has it, and the post's own conditions and formulas read it. Two kinds still go: a value the
    /// post's own language hides as well, as in a save made in that language, and a lookup under a parent that does not
    /// stay as it is, which that editor clears and DynamicFields would refuse.
    /// </para>
    /// </summary>
    internal static IReadOnlyList<(FieldValueInfo Value, JsonElement? Result)> OwnValues(FieldVersionInfo field,
        JsonElement own, JsonElement shown, JsonElement sent, JsonObject values)
    {
        var byKey = ByKey(field);
        var answered = new Reading(byKey, sent);
        var split = JsonSerializer.SerializeToElement(values);
        var kept = field.Values.Where(v => v.Rules?.Formula is null && Stored(own, v.Key) is not null && Raw(split, v.Key) is null
            && LockOf(v, answered) == RuleLock.Hidden).ToList();
        foreach (var value in kept) values[value.Key] = JsonNode.Parse(Stored(own, value.Key)!.Value.GetRawText());

        DropOrphans();
        var results = Calculate();
        // Which of them the post's own language hides is known once its results are in: a condition can read one.
        var left = new Reading(byKey, JsonSerializer.SerializeToElement(values));
        var hidden = kept.Where(v => LockOf(v, left) == RuleLock.Hidden).ToList();
        if (hidden.Count == 0) return results;

        foreach (var value in hidden) Drop(value);
        DropOrphans();
        return Calculate();

        IReadOnlyList<(FieldValueInfo Value, JsonElement? Result)> Calculate()
        {
            var calculated = OwnResults(field, own, shown, sent, JsonSerializer.SerializeToElement(values));
            foreach (var (value, result) in calculated)
                if (result is { } stored) values[value.Key] = JsonNode.Parse(stored.GetRawText());
                else values.Remove(value.Key);
            return calculated;
        }

        void Drop(FieldValueInfo value)
        {
            values.Remove(value.Key);
            kept.Remove(value);
        }

        // One at a time: what hangs under a lookup that goes, goes after it.
        void DropOrphans()
        {
            while (kept.FirstOrDefault(v => ParentOf(v) is { } parent && !Same(parent, own, JsonSerializer.SerializeToElement(values))) is { } orphan)
                Drop(orphan);
        }

        FieldValueInfo? ParentOf(FieldValueInfo value) =>
            value.Form?.Lookup is { ValueKind: JsonValueKind.Object } lookup
            && lookup.TryGetProperty("parentProperty", out var key) && key.ValueKind == JsonValueKind.String
                ? byKey.GetValueOrDefault(key.GetString()!)
                : null;
    }

    /// <summary>
    /// <paramref name="field"/>'s calculated values as a save made in a translation leaves them in the post's own
    /// language, each as it is stored (null: not stored). DynamicFields' editor works them out from the texts it was
    /// given, so what it sends is the translation's result: these are worked out from <paramref name="values"/>, the
    /// post's own values as the save leaves them. <paramref name="own"/>, <paramref name="shown"/> and
    /// <paramref name="sent"/> are as for <see cref="Refused"/>.
    /// <para>
    /// A result stays as Content has it when the save changes none of the post's own values and the editor sent it back
    /// as it was shown, when the value is hidden in the post's own language, and when the formula cannot be worked out
    /// here and the editor read a translated text.
    /// </para>
    /// </summary>
    private static IReadOnlyList<(FieldValueInfo Value, JsonElement? Result)> OwnResults(FieldVersionInfo field,
        JsonElement own, JsonElement shown, JsonElement sent, JsonElement values)
    {
        var calculated = field.Values.Where(v => v.Rules?.Formula is not null).ToList();
        if (calculated.Count == 0) return [];

        bool OwnInputs(JsonElement other) => field.Values.All(v => v.Rules?.Formula is not null || Same(v, values, other));
        var moved = !OwnInputs(own);
        var calculation = Calculation(field, values);

        var results = new List<(FieldValueInfo, JsonElement?)>(calculated.Count);
        foreach (var value in calculated)
        {
            var held = Stored(own, value.Key);
            JsonElement? result;
            if (!moved && Same(value, shown, sent)) result = held;
            else if (calculation is not null && ValueLogic.ComputableKinds.Contains(value.Kind))
                result = calculation.IsVisible(value.Key) ? calculation.Get(value.Key) : held;
            else result = OwnInputs(sent) ? Stored(sent, value.Key) : held;
            // The same result written another way stays as it is stored.
            results.Add((value, Differs(value, Raw(own, value.Key), result is { } r && !IsBlank(r) ? r : null) ? result : held));
        }
        return results;
    }

    /// <summary>
    /// What <paramref name="field"/>'s formulas give for <paramref name="values"/>, hidden values read as empty; null when
    /// DynamicFields' engine as this module has it cannot read one of the formulas or the conditions that hide what they
    /// read (a DynamicFields newer than the package).
    /// </summary>
    private static LogicState? Calculation(FieldVersionInfo field, JsonElement values)
    {
        var logic = new List<LogicValue>(field.Values.Count);
        foreach (var value in field.Values)
        {
            var formula = value.Rules?.Formula;
            if (formula is not null && ValueLogic.FormulaOf(formula) is null) return null;
            ValueCondition? shows = null;
            if (value.Rules?.VisibleWhen is { } when && (shows = Condition(when)) is null) return null;
            logic.Add(new LogicValue(value.Key, value.Label, value.Kind, value.Multiple, value.Required,
                value.Rules is null ? null : new ValueRules(formula, shows)));
        }
        return ValueLogic.Evaluate(logic, values);
    }

    /// <summary>A condition as DynamicFields' engine reads it; null when it asks a question the engine does not have.</summary>
    private static ValueCondition? Condition(FieldCondition condition)
    {
        var tests = new List<ValueTest>();
        foreach (var test in condition.Tests ?? [])
        {
            if (test?.Key is null || !Enum.TryParse<TestOperator>(test.Op, ignoreCase: true, out var op)) return null;
            tests.Add(new ValueTest(test.Key, op, test.To));
        }
        return new ValueCondition(tests, string.Equals(condition.Match, "Any", StringComparison.OrdinalIgnoreCase) ? ConditionMatch.Any : ConditionMatch.All);
    }

    /// <summary>Why <paramref name="value"/> is not saved, in the caller's language.</summary>
    public static string Message(FieldValueInfo value, RuleLock why) => why switch
    {
        RuleLock.Calculated => Texts.T("'{0}' is calculated from other values: it cannot be typed.", value.Label),
        RuleLock.Hidden => Texts.T("'{0}' is hidden by a rule of its field.", value.Label),
        _ => Texts.T("'{0}' is locked until its condition is met.", value.Label)
    };

    /// <summary>
    /// Whether a value is another one than it was (null: empty). DynamicFields' editor writes some back its own way, and
    /// those have not changed: a text trimmed, a box nobody ticked as no, a number as a number, a moment in the browser's
    /// zone and without its seconds, a lookup item as its key and text, a list without its empty items.
    /// </summary>
    private static bool Differs(FieldValueInfo value, JsonElement? was, JsonElement? now) =>
        value is { Kind: "Boolean", Multiple: false }
            ? Ticked(was) != Ticked(now)
            : !Written(value.Kind, was).SequenceEqual(Written(value.Kind, now), StringComparer.Ordinal);

    /// <summary>Whether <paramref name="value"/> is the same in two sets of the field's values, however each writes it.</summary>
    internal static bool Same(FieldValueInfo value, JsonElement one, JsonElement other) =>
        !Differs(value, Raw(one, value.Key), Raw(other, value.Key));

    private static bool Ticked(JsonElement? json) => json is { } value
        && (value.ValueKind == JsonValueKind.True
            || (value.ValueKind == JsonValueKind.String && string.Equals(value.GetString()!.Trim(), "true", StringComparison.OrdinalIgnoreCase)));

    private static IEnumerable<string> Written(string kind, JsonElement? json) => json switch
    {
        null => [],
        { ValueKind: JsonValueKind.Array } list => list.EnumerateArray().Where(i => !IsBlank(i)).Select(i => One(kind, i)),
        { } one => [One(kind, one)]
    };

    private static string One(string kind, JsonElement item)
    {
        if (item.ValueKind == JsonValueKind.Object)
            return item.TryGetProperty("key", out var key) && key.ValueKind == JsonValueKind.String ? key.GetString()! : JsonSerializer.Serialize(item);
        var text = item.ValueKind == JsonValueKind.String ? item.GetString()!.Trim() : item.GetRawText();
        return kind switch
        {
            "Integer" or "Decimal" when Number(text) is { } n => n.ToString("0.############################", CultureInfo.InvariantCulture),
            "DateTime" when Moment(text) is { } m => m.UtcDateTime.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture),
            _ => text
        };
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
        Stored(values, key) is { } value && !IsBlank(value) ? value : null;

    /// <summary>The value as it is stored, an empty one too; null when there is none.</summary>
    private static JsonElement? Stored(JsonElement values, string key) =>
        values.ValueKind == JsonValueKind.Object && values.TryGetProperty(key, out var value) ? value : null;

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
