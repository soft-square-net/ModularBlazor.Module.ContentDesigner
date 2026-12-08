using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.Share.All;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// P28: which dialog edits a content's values. A DynamicFields field may name its own editor dialog
/// (<c>editorDialog</c>, e.g. "Module.Media/edit-image"); the studio opens it when the user's catalog has it, and
/// DynamicFields' generic editor (<see cref="NodeEditorKeys.Dialog"/>) otherwise (decision Q13 a). The canvas
/// double-click (E2), Enter / F2 and the Properties button all resolve the dialog here.
/// </summary>
public sealed partial class StudioSession
{
    /// <summary>
    /// The dialog that edits a content's values (its id, without "content:"), or null when neither the field's own
    /// dialog nor DynamicFields' editor is available.
    /// </summary>
    public ValueEditorDialog? EditorDialogOf(IModuleDialogs dialogs, string contentId)
    {
        if (ContentOf(contentId)?.EditorDialog is { Length: > 0 } own && own != NodeEditorKeys.Dialog && dialogs.IsAvailable(own))
        {
            var info = Info(dialogs, own);
            var readOnly = info?.Provides?.Contains(EditorCapabilities.ReadOnly, StringComparer.Ordinal) == true;
            return new ValueEditorDialog(own, Title(info), Custom: true, readOnly);
        }
        return dialogs.IsAvailable(NodeEditorKeys.Dialog)
            ? new ValueEditorDialog(NodeEditorKeys.Dialog, Title(Info(dialogs, NodeEditorKeys.Dialog)), Custom: false, SupportsReadOnly: true)
            : null;

        static ModuleDialogInfo? Info(IModuleDialogs dialogs, string id) =>
            dialogs.FindProviders(EditorCapabilities.Content).FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.Ordinal));
        static string? Title(ModuleDialogInfo? info) => string.IsNullOrWhiteSpace(info?.Title) ? null : info.Title;
    }

    /// <summary>
    /// The Properties button that opens a content's editor dialog: its label (the dialog's title, else "Open the editor"),
    /// and whether it is disabled, with why. Null when no editor dialog is available. While the values are read only the
    /// button stays enabled and the dialog opens read only, unless the dialog is a field's own that does not declare
    /// <see cref="EditorCapabilities.ReadOnly"/>: then it is disabled, with the reason (decision Q14 a).
    /// </summary>
    public EditorButtonState? EditorButtonOf(IModuleDialogs dialogs, string contentId)
    {
        if (EditorDialogOf(dialogs, contentId) is not { } dialog) return null;
        // A dialog's title comes from its module's catalog entry, in English; the studio translates the titles it knows
        // (DynamicFields' own) and any other its texts happen to hold.
        var label = dialog.Title switch
        {
            null => L["Open the editor"].Value,
            "Edit content" => L["Edit content"].Value,
            var title => L[title].Value
        };
        var reason = ValuesReadOnlyReason(contentId);
        var disabled = reason is not null && !dialog.SupportsReadOnly;
        return new EditorButtonState(dialog, label, reason, disabled);
    }
}

/// <summary>The capabilities a field editor dialog declares (<see cref="ClientDialogAttribute.Provides"/>).</summary>
public static class EditorCapabilities
{
    /// <summary>
    /// A field editor dialog: it takes the run-time parameters (<see cref="ValueEditorRequest.DialogParameters"/>:
    /// field, version, content, style, nodeId, postId, culture, focus, readOnly, reason, richTextReadOnly,
    /// richTextReason) and closes with <c>{ content, style }</c>.
    /// </summary>
    public const string Content = "editor:content";

    /// <summary>The dialog honours <c>readOnly</c> (with <c>reason</c>) and <c>richTextReadOnly</c>: it can open read only.</summary>
    public const string ReadOnly = "editor:read-only";
}

/// <summary>
/// The dialog that edits a content's values (<see cref="StudioSession.EditorDialogOf"/>): its id, its title from the
/// catalog (null when the catalog gives none), whether it is the field's own (<paramref name="Custom"/>) rather than
/// DynamicFields' editor, and whether it can open read only.
/// </summary>
public sealed record ValueEditorDialog(string Id, string? Title, bool Custom, bool SupportsReadOnly);

/// <summary>
/// The Properties button of a content's editor dialog (<see cref="StudioSession.EditorButtonOf"/>). <see cref="Reason"/>:
/// why the values are read only now (null when they may be changed); the dialog opens read only with it, or, when
/// <see cref="Disabled"/>, it is the button's description.
/// </summary>
public sealed record EditorButtonState(ValueEditorDialog Dialog, string Label, string? Reason, bool Disabled)
{
    /// <summary>The dialog opens read only.</summary>
    public bool ReadOnly => Reason is not null && !Disabled;
}
