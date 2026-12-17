using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using soft.square.net.ModularBlazor.Abstractions.Lookups;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;
// The generated client has a JsonObject of its own (the API document names System.Text.Json.Nodes.JsonObject).
using JsonObject = System.Text.Json.Nodes.JsonObject;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// The Properties panel's form of one content: a state per value of its field (DynamicFields' kinds), loaded from the
/// values the canvas shows and written back as the content's whole values object. What the form cannot edit (a
/// recursive lookup, a lookup chosen in a picker, a value of a kind it does not know) is kept as it was. Numbers that do
/// not parse are sent as typed, so Content's check names them.
/// </summary>
public sealed class ContentValues
{
    private ContentValues(string contentId, string fieldKey, int fieldVersion, JsonElement before, IReadOnlyList<ValueState> values)
    {
        ContentId = contentId;
        FieldKey = fieldKey;
        FieldVersion = fieldVersion;
        Before = before;
        Values = values;
    }

    public string ContentId { get; }
    public string FieldKey { get; }
    public int FieldVersion { get; }

    /// <summary>
    /// The values as the form loaded them (what the server compares Content's with), without those taken out of the
    /// content since (<see cref="TakeRemoved"/>).
    /// </summary>
    public JsonElement Before { get; private set; }

    public IReadOnlyList<ValueState> Values { get; }

    /// <summary>Whether a value differs from what was loaded.</summary>
    public bool Dirty => !JsonNode.DeepEquals(JsonNode.Parse(Before.GetRawText()), ToJson());

    /// <summary>
    /// Takes over that values the field no longer has were taken out of the content, when <paramref name="now"/>, the
    /// content's values as the post shows them now, differs from <see cref="Before"/> in nothing else: what is typed stays,
    /// and a save stops sending those values back. False, with nothing taken over, when none is gone or something else
    /// changed too: that is a conflict, which the save answers.
    /// </summary>
    public bool TakeRemoved(JsonElement now)
    {
        if (now.ValueKind != JsonValueKind.Object) return false;
        var left = JsonNode.Parse(Before.GetRawText())!.AsObject();
        var removed = left.Select(p => p.Key)
            .Where(key => Values.All(v => v.Def.Key != key) && !now.TryGetProperty(key, out _)).ToList();
        if (removed.Count == 0) return false;
        foreach (var key in removed) left.Remove(key);
        if (!JsonNode.DeepEquals(left, JsonNode.Parse(now.GetRawText()))) return false;
        Before = now.Clone();
        return true;
    }

    /// <summary>The form of a content's values; <paramref name="values"/> is its values object (or undefined: none yet).</summary>
    public static ContentValues Load(string contentId, string fieldKey, int fieldVersion, IReadOnlyList<WorkspaceBlockValue> defs, JsonElement values)
    {
        var before = values.ValueKind == JsonValueKind.Object ? values.Clone() : JsonSerializer.SerializeToElement(new { });
        return new ContentValues(contentId, fieldKey, fieldVersion, before,
            [.. defs.Select(d => new ValueState(d, before.TryGetProperty(d.Key, out var v) ? v.Clone() : default))]);
    }

    /// <summary>The values object to save: the edited values, and the ones the form does not edit as they were.</summary>
    public JsonObject ToJson()
    {
        var result = new JsonObject();
        var known = Values.Select(v => v.Def.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var property in Before.EnumerateObject().Where(p => !known.Contains(p.Name)))
            result[property.Name] = JsonNode.Parse(property.Value.GetRawText());
        foreach (var value in Values)
            if (value.ToJson() is { } json) result[value.Def.Key] = json;
        return result;
    }

    /// <summary>The required values left empty.</summary>
    public IEnumerable<ValueState> MissingRequired => Values.Where(v => v.Required && v.Editable && !v.HasValue);

    /// <summary>
    /// The values DynamicFields' editor dialog answered (<c>{ content }</c>): they replace the form's (what the form keeps
    /// as it was comes from them too).
    /// </summary>
    public ContentValues With(JsonElement values, IReadOnlyList<WorkspaceBlockValue> defs) =>
        new(ContentId, FieldKey, FieldVersion, Before,
            [.. defs.Select(d => new ValueState(d, values.ValueKind == JsonValueKind.Object && values.TryGetProperty(d.Key, out var v) ? v.Clone() : default))]);

    /// <summary>One value of the form.</summary>
    public sealed class ValueState
    {
        private readonly JsonElement _loaded;

        public ValueState(WorkspaceBlockValue def, JsonElement loaded)
        {
            Def = def;
            _loaded = loaded;
            Lookup = (def.Kind ?? "Text") == "Lookup" ? LookupInfo.From(def.Form?.Lookup) : null;
            if (IsLookup)
            {
                if (loaded.ValueKind == JsonValueKind.Array) Picks = [.. loaded.EnumerateArray().Select(Item).OfType<LookupItem>()];
                else Picked = Item(loaded);
                return;
            }
            if (Kind == "Boolean" && !Multiple)
            {
                Flag = loaded.ValueKind == JsonValueKind.True;
                return;
            }
            if (Multiple)
            {
                Items = loaded.ValueKind == JsonValueKind.Array ? [.. loaded.EnumerateArray().Select(Text)] : [];
                return;
            }
            Value = Text(loaded);
        }

        public WorkspaceBlockValue Def { get; }

        /// <summary>DynamicFields' kind of the value (Text when not said).</summary>
        public string Kind => Def.Kind ?? "Text";

        public bool Multiple => Def.Multiple == true;
        public bool Required => Def.Required == true;

        /// <summary>A Lookup value's binding (null for the other kinds, or a lookup with no binding).</summary>
        public LookupInfo? Lookup { get; }

        public bool IsLookup => Lookup is not null;

        /// <summary>Whether the form edits it: not a recursive lookup, a picker lookup, or a lookup with no binding.</summary>
        public bool Editable => Kind != "Lookup" || Lookup is { Recursive: false, Picker: false };

        public string Value { get; set; } = "";
        public List<string> Items { get; } = [];
        public bool Flag { get; set; }
        public LookupItem? Picked { get; set; }
        public IReadOnlyList<LookupItem> Picks { get; set; } = [];

        /// <summary>The names to show for picked ids (assets, keywords, terms) that the canvas does not name.</summary>
        public Dictionary<string, string> Names { get; } = new(StringComparer.Ordinal);

        /// <summary>The ids picked (Asset, Keyword, Term).</summary>
        public IReadOnlyList<string> Ids => Multiple ? [.. Items.Where(i => i.Trim().Length > 0)] : Value.Trim().Length > 0 ? [Value.Trim()] : [];

        public bool HasValue => IsLookup
            ? Multiple ? Picks.Count > 0 : Picked is not null
            : Kind == "Boolean" && !Multiple ? true : Multiple ? Items.Any(i => i.Trim().Length > 0) : Value.Trim().Length > 0;

        /// <summary>Takes what a picker answered: the ids, in order, and their names.</summary>
        public void Pick(IReadOnlyList<(string Id, string? Name)> picked)
        {
            foreach (var (id, name) in picked)
                if (name is { Length: > 0 }) Names[id] = name;
            if (Multiple)
            {
                Items.Clear();
                Items.AddRange(picked.Select(p => p.Id));
            }
            else Value = picked.FirstOrDefault().Id ?? "";
        }

        public JsonNode? ToJson()
        {
            if (!Editable) return _loaded.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? null : JsonNode.Parse(_loaded.GetRawText());
            if (IsLookup)
            {
                if (Multiple) return Picks.Count == 0 ? null : new JsonArray([.. Picks.Select(Node)]);
                return Picked is null ? null : Node(Picked);
            }
            if (Kind == "Boolean" && !Multiple) return JsonValue.Create(Flag);
            if (Multiple)
            {
                var items = Items.Select(i => i.Trim()).Where(i => i.Length > 0).Select(One).ToList();
                return items.Count == 0 ? null : new JsonArray([.. items]);
            }
            return Value.Trim().Length == 0 ? null : One(Kind == "RichText" ? Value : Value.Trim());
        }

        private JsonNode? One(string text) => Kind switch
        {
            "Integer" when long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) => JsonValue.Create(n),
            "Decimal" when decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) => JsonValue.Create(d),
            "Boolean" => JsonValue.Create(string.Equals(text, "true", StringComparison.OrdinalIgnoreCase)),
            _ => JsonValue.Create(text)
        };

        private static string Text(JsonElement v) => v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? "",
            JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => v.GetRawText(),
            _ => ""
        };

        private static LookupItem? Item(JsonElement v) =>
            v.ValueKind == JsonValueKind.Object && v.TryGetProperty("key", out var key) && key.ValueKind == JsonValueKind.String
                ? new LookupItem(key.GetString()!, v.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String ? text.GetString()! : key.GetString()!)
                : null;

        private static JsonObject Node(LookupItem item) => new() { ["key"] = item.Key, ["text"] = item.Text };
    }

    /// <summary>What the form needs of a Lookup value's binding (DynamicFields' <c>lookup</c>).</summary>
    public sealed record LookupInfo(string Key, bool Recursive, bool Picker, IReadOnlyList<string>? SearchFields, int MinChars, string? ParentProperty)
    {
        public static LookupInfo? From(JsonElement? binding)
        {
            if (binding is not { ValueKind: JsonValueKind.Object } b || Str(b, "key") is not { Length: > 0 } key) return null;
            var fields = b.TryGetProperty("searchFields", out var f) && f.ValueKind == JsonValueKind.Array
                ? (IReadOnlyList<string>)[.. f.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!)]
                : null;
            return new LookupInfo(key,
                b.TryGetProperty("recursive", out var r) && r.ValueKind == JsonValueKind.True,
                string.Equals(Str(b, "mode"), "Picker", StringComparison.OrdinalIgnoreCase)
                    || (b.TryGetProperty("mode", out var m) && m.ValueKind == JsonValueKind.Number && m.TryGetInt32(out var mode) && mode == 1),
                fields,
                b.TryGetProperty("minChars", out var c) && c.TryGetInt32(out var min) ? min : 0,
                Str(b, "parentProperty"));
        }

        private static string? Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }
}
