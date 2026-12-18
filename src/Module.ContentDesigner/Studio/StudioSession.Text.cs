using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// Plain text edited in place on the canvas, saved through Content when the edit is committed (Enter, or the focus
/// leaves). The canvas shows the new text at once, marked as saving; Content's answer then replaces the post. Content
/// decides who may edit a value: a refusal puts the old text back, says why, and the part stays read only until the
/// post is opened again (a 403) or shows in Problems (a 422). A text someone changed meanwhile (409) reloads the post and
/// keeps the caller's text aside (<see cref="SetAsideText"/>) to copy from. A text its field's value rules calculate,
/// lock or hide is not offered at all (<see cref="RuleLockOf"/>). Text edits are not part of the design's undo: Content
/// keeps their history (revisions).
/// </summary>
public sealed partial class StudioSession
{
    private readonly HashSet<string> _savingText = new(StringComparer.Ordinal);
    private readonly HashSet<string> _textRefused = new(StringComparer.Ordinal);

    /// <summary>The parts whose text is being saved now.</summary>
    public IReadOnlySet<string> SavingText => _savingText;

    /// <summary>The last text Content did not take because it changed meanwhile: the part and the caller's text.</summary>
    public (string Part, string Text)? SetAsideText { get; private set; }

    /// <summary>What decides which parts are editable now; the canvas builds its page again when it changes.</summary>
    public string TextState => $"{Locked}|{string.Join(',', _savingText)}|{string.Join(',', _textRefused)}|{LockState()}|{RuleLockState()}";

    public void ClearSetAsideText()
    {
        SetAsideText = null;
        Notify();
    }

    /// <summary>Whether a part may be edited in place now (the canvas offers it only when the server would take it).</summary>
    public bool CanEditText(string part) =>
        !Locked && !_textRefused.Contains(part) && !_savingText.Contains(part) && LockedByOther(part) is null
        && RuleLockOf(part) is null
        && Document is { } document && TextParts.KeyOf(document, part) is not null;

    /// <summary>
    /// What keeps a part's text from being typed by its field's value rules now; null when they leave it to the author.
    /// The workspace says it, decided as the server decides when a text comes.
    /// </summary>
    public WorkspaceRuleLock? RuleLockOf(string? part) =>
        part is not null && Workspace?.RuleLocks is { Count: > 0 } locks && Document is { } document && TextParts.KeyOf(document, part) is { } key
            ? locks.FirstOrDefault(l => l.Part == part && l.Key == key)
            : null;

    /// <summary>A rule lock in words for the author.</summary>
    private static string RuleLockText(WorkspaceRuleLock held) => held.Reason switch
    {
        "calculated" => L["'{0}' is calculated from other values: it cannot be typed.", held.Label].Value,
        "hidden" => L["'{0}' is hidden by a rule of its field.", held.Label].Value,
        _ => L["'{0}' is locked until its condition is met.", held.Label].Value
    };

    /// <summary>What of the rule locks decides which parts are editable now.</summary>
    private string RuleLockState() =>
        Workspace?.RuleLocks is { Count: > 0 } locks ? string.Join(',', locks.Select(l => $"{l.Part}#{l.Key}")) : "";

    /// <summary>The label of the value a part shows when that value is required (null when it may be empty).</summary>
    internal string? RequiredTextLabel(string part, string key)
    {
        if (Workspace is not { } workspace) return null;
        if (part.StartsWith("prop:", StringComparison.Ordinal))
            return workspace.KindValues.FirstOrDefault(v => v.Key == key) is { Required: true } value ? value.Label : null;
        var id = part["content:".Length..];
        var fieldKey = Document is { } document ? StudioThumbs.Block(document, id)?.FieldKey : null;
        return fieldKey is not null && workspace.BlockFields is { } fields && fields.TryGetValue(fieldKey, out var defs)
            && defs.FirstOrDefault(v => v.Key == key) is { Required: true } def ? def.Label : null;
    }

    /// <summary>Saves one text edited in place; false when nothing was saved (the reason is shown).</summary>
    public async Task<bool> EditTextAsync(string part, string text)
    {
        if (Document is not { } before || TextParts.KeyOf(before, part) is not { } key) return false;
        if (!CanEditText(part))
        {
            await _toast(Locked ? L["The post is read only now: you may not change it."]
                : LockedByOther(part) is { } held ? StudioText.Lock(held)
                : RuleLockOf(part) is { } rule ? RuleLockText(rule)
                : L["This text cannot be edited here now."], "warning");
            return false;
        }
        var expected = TextParts.TextOf(before, part, key);
        var next = TextParts.OneLine(text);
        if (next == expected) return true;
        var contentId = part.StartsWith("content:", StringComparison.Ordinal) ? part["content:".Length..] : null;
        if (next.Length == 0 && RequiredTextLabel(part, key) is { } label)
        {
            // An empty text would remove a required value: refused here, in Problems, and the old text stays.
            var nodeId = contentId is null ? null : StudioThumbs.Block(before, contentId)?.NodeId;
            var message = L["'{0}' is required: it cannot be empty.", label].Value;
            Refusals.Add(contentId, [new ContentRefusal(contentId, nodeId, null, "/content/" + key, message)]);
            Notify();
            await _toast(message, "warning");
            return false;
        }

        _savingText.Add(part);
        var edited = TextParts.With(before, part, key, next);
        // The document the canvas draws gets the same text (it is the value's own: no rule hides or calculates a text that can be edited here).
        var drawnBefore = ReferenceEquals(_shownOf, before) ? _shown : null;
        var drawn = drawnBefore is null ? null : TextParts.With(drawnBefore, part, key, next);
        // E4: the content with its new text is checked before it is saved (a post value is not).
        var values = contentId is null ? null : ValueEditing.ValuesOf(edited, contentId);
        var check = values is { } toCheck ? CheckValuesAsync(contentId!, toCheck, now: true) : Task.CompletedTask;
        Take(edited, drawn); // shown at once, marked as saving
        Notify();
        var saved = false;
        try
        {
            await check;
            saved = await RunAsync(async api =>
            {
                try
                {
                    Accept(await api.EditTextAsync(PostId, new TextEdit
                    {
                        Part = part, Key = contentId is null ? null : key, Text = next, Expected = expected, Culture = Culture
                    }));
                    if (contentId is not null) ChangedContents = new HashSet<string> { contentId };
                }
                catch (ContentDesignerApiException e)
                {
                    Take(before, drawnBefore); // the old text comes back
                    switch (e.StatusCode)
                    {
                        case 409:
                            SetAsideText = (part, next);
                            Accept(await api.GetWorkspaceAsync(PostId, Culture));
                            throw new InvalidOperationException(LockedByOther(part) is { } held
                                ? L["{0} Your text is kept aside to copy from.", StudioText.Lock(held)]
                                : L["Someone changed this text in Content meanwhile; it is reloaded. Your text is kept aside to copy from."]);
                        case 422 when ContentRefusals.FromAnswer(AnswerOf(e), contentId) is { Count: > 0 } problems:
                            Refusals.Add(contentId, problems);
                            throw new InvalidOperationException(L["Content refused the text: see Problems."]);
                        case 403:
                            _textRefused.Add(part);
                            break;
                    }
                    throw;
                }
            });
            if (saved)
            {
                RaiseSaved(ModularBlazor.Abstractions.Shell.StudioCommitTargets.Values, part);
                await KeepTextLockAsync(part); // saving is activity too
            }
            return saved;
        }
        finally
        {
            if (contentId is not null)
            {
                if (saved && values is { } submitted) CheckSaved(contentId, submitted);
                else ForgetCheck(contentId); // the old text is back: its findings were of the new one
            }
            _savingText.Remove(part);
            Notify();
        }
    }
}
