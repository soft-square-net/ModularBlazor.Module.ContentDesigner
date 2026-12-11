using System.Text.Json;
using System.Text.Json.Nodes;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// The Writer's format bar applying a mark in place (Studio layout plan, S8): the canvas page computes the new HTML of the
/// content's one rich text value in the browser (contentDesigner.formatBar), and the studio saves it through Content like any
/// other change of values. The rights are the editor's: the level of the caller on that content decides which commands are
/// offered (<see cref="WriterFormat"/>), Content's sanitizer stays the security boundary.
/// </summary>
public sealed partial class StudioSession
{
    /// <summary>
    /// The content's rich text value the bar formats: its key and HTML. Only when the content's field has exactly one rich text
    /// value (otherwise the selection cannot be tied to one) and the value is a string; null otherwise (the bar then opens the editor).
    /// </summary>
    public (string Key, string Html)? RichTextValueOf(string contentId)
    {
        if (ContentOf(contentId) is not { } content || Workspace?.BlockFields is not { } fields || !fields.TryGetValue(content.FieldKey, out var defs))
            return null;
        var rich = defs.Where(d => d.Kind == "RichText").ToList();
        if (rich.Count != 1) return null;
        var values = ValueEditing.ValuesOf(Document, contentId);
        if (values is not { ValueKind: JsonValueKind.Object } o || !o.TryGetProperty(rich[0].Key, out var v) || v.ValueKind != JsonValueKind.String) return null;
        return (rich[0].Key, v.GetString() ?? "");
    }

    /// <summary>Saves new HTML for a content's rich text value (the whole values object, the other values as they were). True when saved.</summary>
    public async Task<bool> SetRichTextAsync(string contentId, string key, string html)
    {
        if (ValuesReadOnlyReason(contentId) is { } reason)
        {
            await _toast(reason, "info"); // the bar's buttons stay enabled while a lock or a refusal holds: say why nothing happened
            return false;
        }
        if (RichTextRefusal(contentId) is { } refusal)
        {
            await _toast(refusal, "info");
            return false;
        }
        if (ValueEditing.ValuesOf(Document, contentId) is not { } before) return false;
        await StartValuesEditAsync(contentId);
        var values = JsonNode.Parse(before.GetRawText())!.AsObject();
        values[key] = html;
        return await EditContentValuesAsync(contentId, JsonSerializer.SerializeToElement(values), before);
    }
}
