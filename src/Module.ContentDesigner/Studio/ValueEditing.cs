using System.Text.Json;
using RenderDocument = soft.square.net.ContentDesigner.Rendering.Model.RenderDocument;

namespace soft.square.net.Module.ContentDesigner.Studio;

// The studio edits a content's values with DynamicFields' node editor, without referencing it (E2, E3):
//  - E2, the dialog "Module.DynamicFields/edit-content": double-click a value on the canvas (or Enter / F2 on the
//    selection). It opens on that value (focus) and is read only when the caller may not change the content now.
//  - E3, the editor inline in Properties: DynamicFields' dock panel "node-editor" of the hosting point
//    "contentdesigner.values", mounted with the host's mb-module-panel root component. The two talk through the page
//    context, as the SEO panel does: the studio sets the request, the panel answers Apply with checked values, and the
//    studio saves them through Content (the same call, rights and conflict rules as the Properties form).
// A tenant without DynamicFields' panel (an older DynamicFields) keeps the studio's own form (ContentValuesForm).

/// <summary>The page-context keys and ids of the studio ↔ DynamicFields node editor contract.</summary>
public static class NodeEditorKeys
{
    /// <summary>DynamicFields' editor dialog of one node.</summary>
    public const string Dialog = "Module.DynamicFields/edit-content";

    /// <summary>The hosting point the inline editor is a dock panel of (no dock lists it).</summary>
    public const string Studio = "contentdesigner.values";

    /// <summary>The inline editor's local id; its contribution id ends in ":node-editor".</summary>
    public const string PanelId = "node-editor";

    /// <summary>Set by the studio: the node to edit (<see cref="ValueEditorRequest"/>, JSON).</summary>
    public const string Request = "dynamicfields.node";

    /// <summary>Set by the panel: the checked values the user applied (<see cref="ValueEditorAnswer"/>); the studio clears it.</summary>
    public const string Apply = "dynamicfields.node.apply";

    /// <summary>Set by the panel to the request's token when the user starts changing it: the studio takes the content's lock.</summary>
    public const string Editing = "dynamicfields.node.editing";

    /// <summary>Set by the panel while its values differ from the request's (<see cref="ValueEditorDraft"/>): the studio checks them (E4).</summary>
    public const string Draft = "dynamicfields.node.draft";
}

/// <summary>The values DynamicFields' editor holds, not applied yet, for the request <see cref="Token"/>.</summary>
public sealed record ValueEditorDraft(string Token, JsonElement Content, JsonElement Style)
{
    public static ValueEditorDraft? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<ValueEditorDraft>(json, ValueEditorRequest.Web); }
        catch (JsonException) { return null; }
    }
}

/// <summary>What the studio asks DynamicFields' editor to show (the dialog's parameters, plus the panel's token).</summary>
public sealed record ValueEditorRequest(
    string Token,
    string Field,
    int? Version,
    JsonElement? Content,
    JsonElement? Style,
    string? NodeId,
    string? PostId,
    string? Culture,
    string? Mode,
    string? Focus,
    bool ReadOnly,
    string? Reason,
    bool Busy,
    Dictionary<string, string>? Issues,
    bool RichTextReadOnly = false,
    string? RichTextReason = null)
{
    internal static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public string ToJson() => JsonSerializer.Serialize(this, Web);

    /// <summary>The edit-content dialog's parameters for this request.</summary>
    public object DialogParameters() => new
    {
        field = Field,
        version = Version,
        content = Content,
        style = Style,
        nodeId = NodeId,
        postId = PostId,
        culture = Culture,
        focus = Focus,
        readOnly = ReadOnly ? true : (bool?)null,
        reason = ReadOnly ? Reason : null,
        richTextReadOnly = RichTextReadOnly ? true : (bool?)null,
        richTextReason = RichTextReadOnly ? RichTextReason : null
    };
}

/// <summary>What DynamicFields' editor answered: checked values for the request <see cref="Token"/>.</summary>
public sealed record ValueEditorAnswer(string Token, long N, string Field, int Version, string? NodeId, JsonElement Content, JsonElement Style)
{
    public static ValueEditorAnswer? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<ValueEditorAnswer>(json, ValueEditorRequest.Web); }
        catch (JsonException) { return null; }
    }
}

/// <summary>Builds the editor's request for one content of the open post.</summary>
public static class ValueEditing
{
    /// <summary>
    /// The request for a content (its id, without "content:"), or null when the post does not show it or its field is
    /// unknown. <paramref name="focus"/>: a value key to open on. The token changes with the values the studio shows
    /// (loaded, saved, changed by someone else) and with the content.
    /// </summary>
    public static ValueEditorRequest? For(StudioSession session, string contentId, string? focus = null, bool busy = false)
    {
        if (session.Document is not { } document || session.Workspace?.Contents.FirstOrDefault(c => c.ContentId == contentId) is not { } content)
            return null;
        var block = StudioThumbs.Block(document, contentId);
        var values = block?.Content is { ValueKind: JsonValueKind.Object } v ? v.Clone() : (JsonElement?)null;
        var style = block?.Style is { ValueKind: JsonValueKind.Object } s ? s.Clone() : (JsonElement?)null;
        var reason = session.ValuesReadOnlyReason(contentId);
        var richText = session.RichTextRefusal(contentId); // the editor shows rich values it may not change
        var issues = session.Refusals.Of(contentId)
            .Where(r => r.Path is { } path && path.StartsWith("/content/", StringComparison.Ordinal))
            .GroupBy(r => r.Path!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Message, StringComparer.Ordinal);
        return new ValueEditorRequest(
            Token(contentId, content.FieldKey, content.FieldVersion, values, style),
            content.FieldKey,
            content.FieldVersion,
            values,
            style,
            content.NodeId,
            session.PostId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            session.Culture,
            null, // the user's own form mode for the field (kept by DynamicFields), else the field's default
            focus,
            reason is not null,
            reason,
            busy,
            issues.Count == 0 ? null : issues,
            richText is not null,
            richText);
    }

    /// <summary>The content's values as the studio shows them, which a save compares Content's with.</summary>
    public static JsonElement? ValuesOf(RenderDocument? document, string contentId) =>
        document is not null && StudioThumbs.Block(document, contentId)?.Content is { ValueKind: JsonValueKind.Object } values ? values.Clone() : null;

    /// <summary>
    /// Whether two requests for one content, <paramref name="now"/> after <paramref name="shown"/>, differ at most in
    /// that values and styles the content's field no longer had then (<paramref name="droppedValues"/>,
    /// <paramref name="droppedStyles"/>) are gone. DynamicFields' editor shows none of those, so for such a request there
    /// is nothing to show anew.
    /// </summary>
    internal static bool SameButRemoved(ValueEditorRequest shown, ValueEditorRequest now,
        IReadOnlyCollection<string> droppedValues, IReadOnlyCollection<string> droppedStyles) =>
        now.Field == shown.Field && now.Version == shown.Version && now.Culture == shown.Culture
        && SameButRemoved(shown.Content, now.Content, droppedValues) && SameButRemoved(shown.Style, now.Style, droppedStyles);

    /// <summary>The same for the values or for the style of the two: each has keys of its own. No object is an empty one.</summary>
    private static bool SameButRemoved(JsonElement? shown, JsonElement? now, IReadOnlyCollection<string> dropped)
    {
        var none = JsonSerializer.SerializeToElement(new { });
        var held = now ?? none;
        var left = (shown ?? none).EnumerateObject()
            .Where(p => held.TryGetProperty(p.Name, out _) || !dropped.Contains(p.Name))
            .ToDictionary(p => p.Name, p => p.Value);
        return JsonElement.DeepEquals(held, JsonSerializer.SerializeToElement(left));
    }

    /// <summary>A token that changes when what the editor shows changes (stable within the page).</summary>
    internal static string Token(string contentId, string field, int version, JsonElement? values, JsonElement? style)
    {
        var text = $"{field}@{version}|{values?.GetRawText()}|{style?.GetRawText()}";
        return $"{contentId}:{Fnv(text):x16}";
    }

    /// <summary>FNV-1a, 64 bits: the same text, the same token, in any browser session.</summary>
    private static ulong Fnv(string text)
    {
        var hash = 14695981039346656037UL;
        foreach (var c in text)
        {
            hash ^= c;
            hash *= 1099511628211UL;
        }
        return hash;
    }

    /// <summary>
    /// What a double-click (or Enter / F2) on a selected part does: edit its text in place, open its values' editor,
    /// or nothing the studio can do here (a post value that is not plain text: edited in Content).
    /// </summary>
    public static ActivateKind Activate(StudioSession session, string? part)
    {
        if (part is null || session.Document is not { } document) return ActivateKind.None;
        if (TextParts.KeyOf(document, part) is not null)
        {
            if (session.CanEditText(part)) return ActivateKind.Text;
            if (session.SavingText.Contains(part)) return ActivateKind.None; // its text is on its way to Content
        }
        if (DesignEditor.IsContent(part) && session.Workspace?.Contents.Any(c => c.ContentId == part["content:".Length..]) == true)
            return ActivateKind.Values;
        return part.StartsWith("prop:", StringComparison.Ordinal) ? ActivateKind.PostValue : ActivateKind.None;
    }
}

/// <summary>What activating a part does (<see cref="ValueEditing.Activate"/>).</summary>
public enum ActivateKind
{
    None,

    /// <summary>MudCanvas edits its text in place (E1).</summary>
    Text,

    /// <summary>The content's values open in DynamicFields' editor (E2).</summary>
    Values,

    /// <summary>A post value that is not plain text: not edited in the studio yet.</summary>
    PostValue
}
