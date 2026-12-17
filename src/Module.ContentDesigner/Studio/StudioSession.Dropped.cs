using System.Text.Json;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// The values and the styles Content holds for a content while the content's field version no longer defines them. Content
/// refuses to send the content for review, or to publish its post, while one is there, and a values save keeps them
/// (<see cref="EditContentValuesAsync"/>). Properties and Problems name them, and one is taken out with a request of its
/// own, after a confirmation, with the rights, the lock and the conflict rules of a values save.
/// </summary>
public sealed partial class StudioSession
{
    private const string UnknownValue = "unknown-value";
    private const string UnknownStyle = "unknown-style";

    /// <summary>The contents with values or styles typed and not applied: taking one out reads the content again, which would drop them.</summary>
    private readonly HashSet<string> _typing = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The values a content of the post holds that its field no longer has, as Content holds them.</summary>
    public IReadOnlyList<WorkspaceDroppedValue> DroppedValuesOf(string contentId) => ContentOf(contentId)?.Dropped ?? [];

    /// <summary>The styles a content of the post holds that its field no longer has, as Content holds them.</summary>
    public IReadOnlyList<WorkspaceDroppedStyle> DroppedStylesOf(string contentId) => ContentOf(contentId)?.DroppedStyles ?? [];

    /// <summary>
    /// The value a problem is about, when it is one a content's field no longer has: the problem is in the content's node
    /// and at that value. Null for any other problem. Content's feed names no issue code, so only another code rules a
    /// problem out.
    /// </summary>
    public (string ContentId, string Key)? DroppedValueOf(StudioProblem problem) =>
        DroppedOf(problem, UnknownValue, ContentRefusals.ValueAt, c => c.Dropped?.Select(d => d.Key));

    /// <summary>The same for a style: the problem is in the content's node and at a style its field no longer has.</summary>
    public (string ContentId, string Key)? DroppedStyleOf(StudioProblem problem) =>
        DroppedOf(problem, UnknownStyle, ContentRefusals.StyleAt, c => c.DroppedStyles?.Select(d => d.Key));

    private (string ContentId, string Key)? DroppedOf(StudioProblem problem, string issue, Func<string?, string?> keyAt,
        Func<WorkspaceContent, IEnumerable<string>?> dropped)
    {
        if (Workspace is null || problem.NodeId is not { } nodeId) return null;
        if ((problem.Design?.IssueCode ?? problem.Refusal?.IssueCode) is { } code && code != issue) return null;
        if (keyAt(problem.Path) is not { } key) return null;
        var content = Workspace.Contents.FirstOrDefault(c => c.NodeId == nodeId);
        return content is not null && dropped(content)?.Contains(key) == true ? (content.ContentId, key) : null;
    }

    /// <summary>Why the values and the styles a content's field no longer has cannot be taken out now; null when they can.</summary>
    public string? RemovalBlockedReason(string contentId) =>
        ValuesReadOnlyReason(contentId)
        ?? (_typing.Contains(contentId) ? L["Apply or cancel your changes to this content's values first."].Value : null);

    /// <summary>
    /// Takes a value a content's field no longer has out of the content, through Content as one revision.
    /// <paramref name="revision"/> is the content's revision when the user was asked: a content changed since is read
    /// again, and nothing is removed. A 422 lists Content's refusals in Problems. True when removed.
    /// </summary>
    public Task<bool> RemoveDroppedValueAsync(string contentId, string key, int revision) => RunAsync(async api =>
    {
        if (ContentOf(contentId) is not { } content || content.Dropped?.Any(d => d.Key == key) != true)
            throw new InvalidOperationException(L["This value is not there any more."]);
        await TakeOutAsync(api, contentId,
            () => api.RemoveContentValueAsync(PostId, contentId,
                new ContentValueRemoval { Key = key, Revision = revision, Before = SavedValues(contentId), Culture = Culture }),
            L["Someone changed this content in Content meanwhile; it is reloaded. Look at the value again."],
            L["Content refused to remove the value: see Problems."]);
        Refusals.ClearValue(content.NodeId, key, Document);
        await TakenOutAsync(contentId, L["The value is removed."]);
    });

    /// <summary>Takes a style a content's field no longer has out of the content, as <see cref="RemoveDroppedValueAsync"/> takes a value out.</summary>
    public Task<bool> RemoveDroppedStyleAsync(string contentId, string key, int revision) => RunAsync(async api =>
    {
        if (ContentOf(contentId) is not { } content || content.DroppedStyles?.Any(d => d.Key == key) != true)
            throw new InvalidOperationException(L["This style is not there any more."]);
        await TakeOutAsync(api, contentId,
            () => api.RemoveContentStyleAsync(PostId, contentId,
                new ContentStyleRemoval { Key = key, Revision = revision, Before = SavedStyle(contentId), Culture = Culture }),
            L["Someone changed this content in Content meanwhile; it is reloaded. Look at the style again."],
            L["Content refused to remove the style: see Problems."]);
        Refusals.ClearStyle(content.NodeId, key, Document);
        await TakenOutAsync(contentId, L["The style is removed."]);
    });

    /// <summary>One removal's request, with what both kinds share: the blockers, the lock, and what a refusal says.</summary>
    private async Task TakeOutAsync(ContentDesignerClient api, string contentId, Func<Task<WorkspaceDto>> request, string changed, string refused)
    {
        if (RemovalBlockedReason(contentId) is { } blocked) throw new InvalidOperationException(blocked);
        await StartValuesEditAsync(contentId); // the lock first, as for changing the values
        if (ValuesReadOnlyReason(contentId) is { } held) throw new InvalidOperationException(held);
        try
        {
            Accept(await request());
        }
        catch (ContentDesignerApiException e)
        {
            switch (e.StatusCode)
            {
                case 409:
                    Accept(await api.GetWorkspaceAsync(PostId, Culture));
                    throw new InvalidOperationException(changed);
                case 422 when ContentRefusals.FromAnswer(AnswerOf(e), contentId) is { Count: > 0 } problems:
                    Refusals.Add(contentId, problems);
                    throw new InvalidOperationException(refused);
                case 403:
                    RefuseValues(contentId); // read only for the rest of the visit, as a values save refused
                    break;
            }
            throw;
        }
        Refusals.Clear(contentId);
    }

    /// <summary>The content is saved without it: what is left is checked again, so the last Check's finding of it goes.</summary>
    private async Task TakenOutAsync(string contentId, string done)
    {
        ChangedContents = new HashSet<string> { contentId };
        ForgetCheck(contentId); // a style taken out leaves the values as they were, which a check of them would still hold for
        await CheckValuesAsync(contentId, SavedValues(contentId), now: true);
        await _toast(done, "success");
        RaiseSaved(ModularBlazor.Abstractions.Shell.StudioCommitTargets.Values, ContentPartPrefix + contentId);
    }

    /// <summary>
    /// The problem details a call was refused with, as text. For a status the API declares (422 for a values save), the
    /// client reads them into the exception and leaves <c>Response</c> empty; for any other they are in <c>Response</c>.
    /// </summary>
    internal static string? AnswerOf(ContentDesignerApiException e) =>
        e is ContentDesignerApiException<ProblemDetails> { Result: { } answer } ? JsonSerializer.Serialize(answer) : e.Response;

    /// <summary>
    /// Values an editor sent while they are typed, and the style it sent with them (null for none). They are compared
    /// without what the field no longer has: DynamicFields' editor builds its values and its style from the field's, so it
    /// leaves those out.
    /// </summary>
    private void NoteTyping(string contentId, JsonElement values, JsonElement? style) =>
        SetTyping(contentId, ContentOf(contentId) is not null
            && (values.ValueKind == JsonValueKind.Object && !JsonElement.DeepEquals(WithoutDropped(contentId, values), WithoutDropped(contentId, SavedValues(contentId)))
                || style is { ValueKind: JsonValueKind.Object } typed && !JsonElement.DeepEquals(WithDroppedStyles(contentId, typed), SavedStyle(contentId))));

    private void SetTyping(string contentId, bool typing)
    {
        if (typing ? _typing.Add(contentId) : _typing.Remove(contentId)) Notify();
    }

    private JsonElement WithoutDropped(string contentId, JsonElement values)
    {
        var dropped = DroppedValuesOf(contentId);
        if (dropped.Count == 0 || values.ValueKind != JsonValueKind.Object) return values;
        return JsonSerializer.SerializeToElement(values.EnumerateObject()
            .Where(p => dropped.All(d => d.Key != p.Name)).ToDictionary(p => p.Name, p => p.Value));
    }

    /// <summary>
    /// Values an editor sent, as a values save stores them: with the values the field no longer has, as Content holds them
    /// whatever came for them. In a translated language the studio's form sends back their translation.
    /// </summary>
    private JsonElement WithDroppedValues(string contentId, JsonElement values)
    {
        var dropped = DroppedValuesOf(contentId);
        if (dropped.Count == 0 || values.ValueKind != JsonValueKind.Object) return values;
        var stored = values.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
        foreach (var held in dropped) stored[held.Key] = held.Value;
        return JsonSerializer.SerializeToElement(stored);
    }

    /// <summary>A style an editor sent, as a values save stores it: with the styles the field no longer has, as Content holds them.</summary>
    private JsonElement WithDroppedStyles(string contentId, JsonElement style)
    {
        var dropped = DroppedStylesOf(contentId);
        if (dropped.Count == 0 || style.ValueKind != JsonValueKind.Object) return style;
        var stored = style.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
        foreach (var held in dropped) stored[held.Key] = held.Value;
        return JsonSerializer.SerializeToElement(stored);
    }

    /// <summary>The content's style as the studio shows it (an empty object when it has none). A style has no translations.</summary>
    private JsonElement SavedStyle(string contentId) =>
        Document is { } document && StudioThumbs.Block(document, contentId)?.Style is { ValueKind: JsonValueKind.Object } style
            ? style.Clone() : JsonSerializer.SerializeToElement(new { });
}
