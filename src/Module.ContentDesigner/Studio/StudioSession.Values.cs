using System.Text.Json;
using soft.square.net.ContentDesigner.Rendering;
using RenderBlock = soft.square.net.ContentDesigner.Rendering.Model.RenderBlock;
using soft.square.net.ModularBlazor.Abstractions;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// A content's values edited with DynamicFields' editor (E2: its dialog, from the canvas; E3: inline in Properties),
/// with the rights of text edited in place (E1): the post must not be read only, nobody else may hold the content's
/// lock, and a content Content refused to let the caller change (403) stays read only until the post is opened again.
/// Starting to change values takes the caller's lock, as typing text does. Values are saved through Content
/// (<see cref="EditContentValuesAsync"/>), so they are not part of the design's undo: Content keeps their revisions.
/// </summary>
public sealed partial class StudioSession
{
    private readonly HashSet<string> _valuesRefused = new(StringComparer.Ordinal);

    /// <summary>
    /// MD3: the withdrawn files the post shows. <see cref="WithdrawnValue.ContentId"/> is the content whose editor
    /// replaces it; null for a post value or a block that is no content of its own, which are edited in Content.
    /// </summary>
    public IReadOnlyList<WithdrawnValue> WithdrawnValues()
    {
        if (Document is not { } document) return [];
        var found = new List<WithdrawnValue>();
        found.AddRange(Withdrawn.Of(document.Root).Select(w => new WithdrawnValue(null, w.Key, w.Key)));
        void Walk(RenderBlock block)
        {
            var id = ContentOf(block.Id) is not null ? block.Id : null;
            found.AddRange(Withdrawn.Of(block.Content).Select(w => new WithdrawnValue(id, w.Key, StudioText.Field(block.FieldKey))));
            foreach (var child in block.Children ?? []) Walk(child);
        }
        foreach (var block in document.Contents) Walk(block);
        return found;
    }

    /// <summary>Whether <paramref name="values"/> change a rich text value of the content's field from <paramref name="before"/>.</summary>
    private bool ChangesRichText(string contentId, JsonElement values, JsonElement? before)
    {
        if (ContentOf(contentId) is not { } content || Workspace?.BlockFields is not { } fields || !fields.TryGetValue(content.FieldKey, out var defs))
            return false;
        static string? Raw(JsonElement? values, string key) =>
            values is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(key, out var v) && v.ValueKind != JsonValueKind.Null ? v.GetRawText() : null;
        return defs.Any(d => d.Kind == "RichText" && Raw(values, d.Key) != Raw(before, d.Key));
    }

    /// <summary>Whether the caller may change a content's values here now (Content still decides on save).</summary>
    public bool CanEditValues(string contentId) => ValuesReadOnlyReason(contentId) is null;

    /// <summary>Why a content's values are read only now; null when they may be changed.</summary>
    public string? ValuesReadOnlyReason(string contentId)
    {
        if (ContentOf(contentId) is null) return L["This content is not in the post."];
        if (Locked) return L["The post is read only now: you may not change it."];
        if (LockedByOther(ContentPartPrefix + contentId) is { } held) return $"{StudioText.Lock(held)} {L["You can read it, not change it."]}";
        if (_valuesRefused.Contains(contentId) || _textRefused.Contains(ContentPartPrefix + contentId))
            return L["Content does not let you change this content."];
        return null;
    }

    /// <summary>The caller starts changing a content's values: takes (or keeps) their lock, as editing text does.</summary>
    public async Task StartValuesEditAsync(string contentId)
    {
        if (!CanEditValues(contentId)) return;
        await LockAsync(contentId, refresh: LockOf(contentId) is { Mine: true });
    }

    /// <summary>Content refused the caller this content (403): read only for the rest of the visit.</summary>
    internal void RefuseValues(string contentId)
    {
        if (_valuesRefused.Add(contentId)) Notify();
    }

    /// <summary>
    /// A double-click on a part of the canvas, or Enter / F2 on the selection: plain text is edited in place (E1, which
    /// MudCanvas starts), a content's other values open in DynamicFields' editor on the value picked (E2), and a post
    /// value that is not plain text says where it is edited. A text the field's rules keep from being typed says why.
    /// </summary>
    public async Task<ActivateKind> ActivateAsync(IModuleDialogs dialogs, string? part)
    {
        var kind = ValueEditing.Activate(this, part);
        switch (kind)
        {
            case ActivateKind.Text:
                await StartTextEditAsync(part);
                break;
            case ActivateKind.Values:
                if (RuleLockOf(part) is { } rule) await _toast(RuleLockText(rule), "info");
                var focus = Target is { Property: { Length: > 0 } property } target && target.Part == part ? property : null;
                await OpenValueEditorAsync(dialogs, part![ContentPartPrefix.Length..], focus);
                break;
            case ActivateKind.PostValue:
                await _toast(RuleLockOf(part) is { } held ? RuleLockText(held) : L["This value of the post is edited in Content."], "info");
                break;
        }
        return kind;
    }

    /// <summary>
    /// E2 / P28: the editor dialog of a content (<see cref="EditorDialogOf"/>: the field's own, else DynamicFields'), on
    /// one value (<paramref name="focus"/>), read only when the caller may not change it now (with the reason). A field's
    /// own dialog that cannot open read only is not opened then (Q14 a). What it answers is checked (E4) and saved
    /// through Content; true when saved.
    /// </summary>
    public async Task<bool> OpenValueEditorAsync(IModuleDialogs dialogs, string contentId, string? focus = null)
    {
        if (EditorDialogOf(dialogs, contentId) is not { } dialog)
        {
            await _toast(L["DynamicFields' editor is not available here: edit the values in Properties."], "info");
            return false;
        }
        await StartValuesEditAsync(contentId); // the lock first: someone else's makes the editor read only
        if (ValueEditing.For(this, contentId, focus) is not { } request) return false;
        if (request.ReadOnly && !dialog.SupportsReadOnly)
        {
            await _toast(request.Reason ?? L["You may not change this content now."], "info");
            return false;
        }
        var shown = DialogShownNow(contentId, request.Version, ValueEditing.ValuesOf(Document, contentId));
        DialogResult result;
        try
        {
            result = await dialogs.ShowAsync(dialog.Id, request.DialogParameters());
        }
        catch (ModuleDialogException e)
        {
            await _toast(e.Message, "error");
            return false;
        }
        if (request.ReadOnly || result.Canceled || result.Data is not { ValueKind: JsonValueKind.Object } data
            || !data.TryGetProperty("content", out var content))
            return false;
        var style = data.TryGetProperty("style", out var s) && s.ValueKind == JsonValueKind.Object ? s.Clone() : (JsonElement?)null;
        var values = content.ValueKind == JsonValueKind.Object ? content.Clone() : JsonSerializer.SerializeToElement(new { });
        var saved = await SaveDialogValuesAsync(contentId, shown, values, style);
        if (!saved) DropDraftCheck(contentId); // the dialog is closed: nothing holds those values now
        return saved;
    }

    /// <summary>
    /// What a content's editor dialog opens on: the values and the style its answer is compared with, and what tells later
    /// whether anything but a removal happened to the content while it was open.
    /// </summary>
    internal sealed record DialogShown(JsonElement? Before, int? FieldVersion, string? Culture, JsonElement Style,
        IReadOnlyList<string> Dropped, IReadOnlyList<string> DroppedStyles);

    /// <summary>Taken before the dialog opens, with the field version it opens on and the values its answer will be compared with.</summary>
    internal DialogShown DialogShownNow(string contentId, int? fieldVersion, JsonElement? before) =>
        new(before, fieldVersion, Culture, SavedStyle(contentId),
            [.. DroppedValuesOf(contentId).Select(d => d.Key)], [.. DroppedStylesOf(contentId).Select(d => d.Key)]);

    /// <summary>
    /// Saves what a content's editor dialog answered, as <see cref="EditContentValuesAsync"/>. The dialog is closed by then,
    /// so what was typed goes with a refused save, and a value the field no longer had is compared too, though no editor
    /// shows it: when all that happened since <paramref name="shown"/> is that somebody took such values out, and maybe
    /// styles the field no longer had, the answer is compared with the values left. That is at once when the studio has
    /// read the post again, else when Content has answered that the content changed.
    /// </summary>
    internal Task<bool> SaveDialogValuesAsync(string contentId, DialogShown shown, JsonElement values, JsonElement? style) =>
        SaveValuesAsync(contentId, values, shown.Before, style, shown.Style, () => WithoutRemoved(contentId, shown, values, style));

    /// <summary>
    /// A dialog's answer and what to compare it with, without the values and styles taken out of the content since the dialog
    /// opened (a field's own dialog may send them back: Content refuses a value it does not hold, and a style would be there
    /// again). Null when no value was taken out, or when anything else changed too.
    /// </summary>
    private (JsonElement Values, JsonElement Before, JsonElement? Style)? WithoutRemoved(string contentId, DialogShown shown, JsonElement values, JsonElement? style)
    {
        if (shown.Before is not { } before || Culture != shown.Culture || ContentOf(contentId)?.FieldVersion != shown.FieldVersion) return null;
        var held = SavedStyle(contentId);
        string[] removedStyles = [.. shown.DroppedStyles.Where(key => !held.TryGetProperty(key, out _))];
        if (!SameBut(held, shown.Style, removedStyles)) return null;
        var now = SavedValues(contentId);
        string[] removed = [.. shown.Dropped.Where(key => !now.TryGetProperty(key, out _))];
        if (removed.Length == 0 || !SameBut(now, before, removed)) return null;
        return (Without(values, removed), now, style is { } answered ? Without(answered, removedStyles) : null);
    }

    private static JsonElement Without(JsonElement answer, string[] keys) =>
        JsonSerializer.SerializeToElement(answer.EnumerateObject().Where(p => !keys.Contains(p.Name)).ToDictionary(p => p.Name, p => p.Value));
}

/// <summary>A withdrawn file of the open post (<see cref="StudioSession.WithdrawnValues"/>).</summary>
public sealed record WithdrawnValue(string? ContentId, string Key, string Label);
