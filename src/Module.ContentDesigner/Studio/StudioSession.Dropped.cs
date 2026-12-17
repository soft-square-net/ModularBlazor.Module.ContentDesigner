using System.Text.Json;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// The values Content holds for a content while the content's field version no longer defines them. Content refuses to
/// send the content for review, or to publish its post, while one is there, and a values save keeps them
/// (<see cref="EditContentValuesAsync"/>). Properties and Problems name them, and one is taken out with a request of its
/// own, after a confirmation, with the rights, the lock and the conflict rules of a values save.
/// </summary>
public sealed partial class StudioSession
{
    private const string UnknownValue = "unknown-value";

    /// <summary>The contents with values typed and not applied: taking a value out reads the content again, which would drop them.</summary>
    private readonly HashSet<string> _typing = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The values a content of the post holds that its field no longer has, as Content holds them.</summary>
    public IReadOnlyList<WorkspaceDroppedValue> DroppedValuesOf(string contentId) => ContentOf(contentId)?.Dropped ?? [];

    /// <summary>
    /// The value a problem is about, when it is one a content's field no longer has: the problem is in the content's node
    /// and at that value. Null for any other problem. Content's feed names no issue code, so only another code rules a
    /// problem out.
    /// </summary>
    public (string ContentId, string Key)? DroppedValueOf(StudioProblem problem)
    {
        if (Workspace is null || problem.NodeId is not { } nodeId) return null;
        if ((problem.Design?.IssueCode ?? problem.Refusal?.IssueCode) is { } code && code != UnknownValue) return null;
        if (ContentRefusals.ValueAt(problem.Path) is not { } key) return null;
        var content = Workspace.Contents.FirstOrDefault(c => c.NodeId == nodeId);
        return content?.Dropped?.Any(d => d.Key == key) == true ? (content.ContentId, key) : null;
    }

    /// <summary>Why a content's values its field no longer has cannot be taken out now; null when they can.</summary>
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
        if (RemovalBlockedReason(contentId) is { } blocked) throw new InvalidOperationException(blocked);
        await StartValuesEditAsync(contentId); // the lock first, as for changing the values
        if (ValuesReadOnlyReason(contentId) is { } held) throw new InvalidOperationException(held);
        try
        {
            Accept(await api.RemoveContentValueAsync(PostId, contentId,
                new ContentValueRemoval { Key = key, Revision = revision, Before = SavedValues(contentId), Culture = Culture }));
        }
        catch (ContentDesignerApiException e)
        {
            switch (e.StatusCode)
            {
                case 409:
                    Accept(await api.GetWorkspaceAsync(PostId, Culture));
                    throw new InvalidOperationException(L["Someone changed this content in Content meanwhile; it is reloaded. Look at the value again."]);
                case 422 when ContentRefusals.FromAnswer(AnswerOf(e), contentId) is { Count: > 0 } problems:
                    Refusals.Add(contentId, problems);
                    throw new InvalidOperationException(L["Content refused to remove the value: see Problems."]);
                case 403:
                    RefuseValues(contentId); // read only for the rest of the visit, as a values save refused
                    break;
            }
            throw;
        }
        Refusals.Clear(contentId);
        Refusals.ClearValue(content.NodeId, key, Document);
        ChangedContents = new HashSet<string> { contentId };
        await CheckValuesAsync(contentId, SavedValues(contentId), now: true); // the last Check's finding of the value goes
        await _toast(L["The value is removed."], "success");
        RaiseSaved(ModularBlazor.Abstractions.Shell.StudioCommitTargets.Values, ContentPartPrefix + contentId);
    });

    /// <summary>
    /// The problem details a call was refused with, as text. For a status the API declares (422 for a values save), the
    /// client reads them into the exception and leaves <c>Response</c> empty; for any other they are in <c>Response</c>.
    /// </summary>
    internal static string? AnswerOf(ContentDesignerApiException e) =>
        e is ContentDesignerApiException<ProblemDetails> { Result: { } answer } ? JsonSerializer.Serialize(answer) : e.Response;

    /// <summary>
    /// Values an editor sent while they are typed. They are compared without the values the field no longer has:
    /// DynamicFields' editor builds its values from the field's, so it leaves those out.
    /// </summary>
    private void NoteTyping(string contentId, JsonElement values) =>
        SetTyping(contentId, values.ValueKind == JsonValueKind.Object && ContentOf(contentId) is not null
            && !JsonElement.DeepEquals(WithoutDropped(contentId, values), WithoutDropped(contentId, SavedValues(contentId))));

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
}
