using System.Text.Json;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// E4: checks while typing. The values of one content as an editor holds them, not saved yet, are checked by
/// DynamicFields (its validate-node, through <c>POST /check-node</c>), and what it finds stands in Problems and on the
/// canvas in place of the last Check's <c>content</c> findings of that node, so neither waits for a whole Check.
/// The check is advice: it never stops a save (Content decides), it shows no error when it cannot be made, and its
/// findings go with the values they were about (the edit cancelled, the content changed, a later Check).
/// </summary>
public sealed partial class StudioSession
{
    private const string ContentCode = "content";

    /// <summary>
    /// One content's check: the field version it was made against, the values it was saved with then
    /// (<see cref="Baseline"/>), the ones an editor held (<see cref="Draft"/>), what Content held for it that can be removed
    /// (<see cref="Held"/>) and the findings. It holds while the content is on that version and shows either of the two,
    /// leaving aside the values removed since. A value or a style removed since takes only its own finding with it
    /// (<see cref="OfRemoved"/>).
    /// </summary>
    private sealed record NodeChecked(string NodeId, int FieldVersion, JsonElement Baseline, JsonElement Draft, HeldThen Held,
        IReadOnlyList<DesignProblem> Problems);

    /// <summary>
    /// What Content held for a content when findings about the content were asked for: the keys of the values its field no
    /// longer had, and the keys of its styles.
    /// </summary>
    private sealed record HeldThen(string ContentId, IReadOnlyList<string> Values, IReadOnlyList<string> Styles);

    /// <summary>By node, what Content held when the last Check was asked for.</summary>
    private Dictionary<string, HeldThen> _reportHeld = [];

    private readonly Dictionary<string, NodeChecked> _checked = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CancellationTokenSource> _checking = new(StringComparer.Ordinal);
    private bool _checkRefused;
    private static readonly TimeSpan BeforeSave = TimeSpan.FromSeconds(5);

    /// <summary>How long the values must rest while they are typed before they are checked.</summary>
    public TimeSpan CheckDelay { get; set; } = TimeSpan.FromMilliseconds(600);

    /// <summary>Counts the changes of the checks made while typing.</summary>
    public int NodeChecksVersion { get; private set; }

    /// <summary>
    /// Checks a content's values (its whole values object) as they are now: after <see cref="CheckDelay"/> while typing
    /// (a later call takes this one's place), or at once before a save (<paramref name="now"/>). Values equal to the
    /// saved ones need no check while typing. <paramref name="style"/>: null checks the content's own.
    /// </summary>
    public async Task CheckValuesAsync(string contentId, JsonElement values, JsonElement? style = null, bool now = false)
    {
        StopChecking(contentId);
        if (!now) NoteTyping(contentId, values, style);
        if (_checkRefused || values.ValueKind != JsonValueKind.Object || ContentOf(contentId) is not { } content) return;
        var saved = SavedValues(contentId);
        // The same values are not checked again, unless a value was removed since: they may still carry that one.
        if (_checked.TryGetValue(contentId, out var known) && Holds(contentId, known) && RemovedSince(saved, known.Held).Length == 0
            && JsonElement.DeepEquals(known.Draft, values)) return;
        if (!now && JsonElement.DeepEquals(values, saved))
        {
            ForgetDraftCheck(contentId); // a style may still be changed: whether something is typed was noted above
            return;
        }
        var draft = values.Clone();
        // What an editor sent is checked as it will be saved: with the values and the styles the field no longer has, which
        // stay. The draft itself stays as it came: a save is matched to its check by it (CheckSaved).
        var nodeValues = WithDroppedValues(contentId, draft);
        var held = HeldNow(contentId);
        var nodeStyle = style is { } sent ? WithDroppedStyles(contentId, sent) : Document is { } document ? StudioThumbs.Block(document, contentId)?.Style : null;
        var cancel = new CancellationTokenSource();
        _checking[contentId] = cancel;
        if (now) cancel.CancelAfter(BeforeSave); // a slow check never holds the save back
        try
        {
            if (!now) await Task.Delay(CheckDelay, cancel.Token);
            var report = await _api().CheckNodeAsync(new NodeCheck
            {
                Field = content.FieldKey,
                FieldVersion = content.FieldVersion,
                Content = nodeValues,
                Style = nodeStyle is { ValueKind: JsonValueKind.Object } s ? s.Clone() : null,
                NodeId = content.NodeId
            }, cancel.Token);
            if (cancel.IsCancellationRequested) return;
            _checked[contentId] = new NodeChecked(content.NodeId, content.FieldVersion, saved, draft, held, [.. report.Problems]);
            ChecksChanged();
        }
        catch (ContentDesignerApiException e) when (e.StatusCode == 403)
        {
            _checkRefused = true; // the caller may not read the field: no checks for the rest of the visit
        }
        catch (Exception)
        {
            // Advice only: not reachable, or an older server. The save and the next Check still say what is wrong.
        }
        finally
        {
            if (_checking.GetValueOrDefault(contentId) == cancel) _checking.Remove(contentId);
            cancel.Dispose();
        }
    }

    /// <summary>The edit was dropped (cancelled, or its editor closed): the findings of values never saved go with it.</summary>
    public void DropDraftCheck(string contentId)
    {
        StopChecking(contentId);
        SetTyping(contentId, false);
        ForgetDraftCheck(contentId);
    }

    private void ForgetDraftCheck(string contentId)
    {
        if (_checked.TryGetValue(contentId, out var check) && (!Holds(contentId, check) || Unsaved(contentId, check))) ForgetCheck(contentId);
    }

    /// <summary>Whether a problem was found in values that are not saved yet.</summary>
    public bool IsUnsaved(StudioProblem problem) =>
        problem is { Code: ContentCode, Refused: false, NodeId: { } nodeId }
        && _checked.Any(c => c.Value.NodeId == nodeId && Holds(c.Key, c.Value) && Unsaved(c.Key, c.Value));

    /// <summary>
    /// The last Check's findings, with each checked node's <c>content</c> findings replaced by its own check, and without
    /// those about a value or a style removed since.
    /// </summary>
    private List<DesignProblem> DesignFindings()
    {
        var findings = Report?.Problems?.ToList() ?? [];
        findings.RemoveAll(p => p.NodeId is { } node && OfRemoved(p, _reportHeld.GetValueOrDefault(node)));
        var checks = _checked.Where(c => Holds(c.Key, c.Value)).Select(c => c.Value).ToList();
        if (checks.Count == 0) return findings;
        var nodes = checks.Select(c => c.NodeId).ToHashSet(StringComparer.Ordinal);
        findings.RemoveAll(p => p.Code == ContentCode && p.NodeId is { } node && nodes.Contains(node));
        findings.AddRange(checks.SelectMany(c => c.Problems.Where(p => !OfRemoved(p, c.Held))));
        return findings;
    }

    /// <summary>
    /// Whether a finding is about a value or a style the field does not have, which Content held when the finding was asked
    /// for and does not hold now. The content's own values and style say so: the workspace also names none as dropped while
    /// the field is not known.
    /// </summary>
    private bool OfRemoved(DesignProblem finding, HeldThen? then)
    {
        if (then is null || finding.Code != ContentCode) return false;
        if (finding.IssueCode is null or UnknownValue && ContentRefusals.ValueAt(finding.Path) is { } value)
            return then.Values.Contains(value) && !SavedValues(then.ContentId).TryGetProperty(value, out _);
        if (finding.IssueCode is null or UnknownStyle && ContentRefusals.StyleAt(finding.Path) is { } style)
            return then.Styles.Contains(style) && !SavedStyle(then.ContentId).TryGetProperty(style, out _);
        return false;
    }

    /// <summary>What Content holds for a content now, to tell later what of it was removed.</summary>
    private HeldThen HeldNow(string contentId) => new(contentId, [.. DroppedValuesOf(contentId).Select(d => d.Key)],
        [.. SavedStyle(contentId).EnumerateObject().Select(p => p.Name)]);

    /// <summary>The same for every content of the post, by its node: taken before a whole Check is asked for.</summary>
    private Dictionary<string, HeldThen> HeldNowByNode() =>
        Workspace?.Contents.DistinctBy(c => c.NodeId).ToDictionary(c => c.NodeId, c => HeldNow(c.ContentId), StringComparer.Ordinal) ?? [];

    /// <summary>
    /// Content took the values: their check now describes what is saved (Content may have tidied them). A check of other
    /// values is dropped.
    /// </summary>
    private void CheckSaved(string contentId, JsonElement submitted)
    {
        StopChecking(contentId);
        SetTyping(contentId, false);
        if (!_checked.TryGetValue(contentId, out var check)) return;
        if (!JsonElement.DeepEquals(check.Draft, submitted))
        {
            ForgetCheck(contentId);
            return;
        }
        var saved = SavedValues(contentId);
        _checked[contentId] = check with { Baseline = saved, Draft = saved };
        ChecksChanged();
    }

    /// <summary>A whole Check read what is saved: it speaks for it. Values still unsaved keep their findings.</summary>
    private void ForgetSavedChecks()
    {
        foreach (var contentId in _checked.Where(c => !Holds(c.Key, c.Value) || !Unsaved(c.Key, c.Value)).Select(c => c.Key).ToList())
            ForgetCheck(contentId);
    }

    private void ForgetCheck(string contentId)
    {
        if (_checked.Remove(contentId)) ChecksChanged();
    }

    private void ChecksChanged()
    {
        NodeChecksVersion++;
        Notify();
    }

    private void StopChecking(string contentId)
    {
        if (_checking.Remove(contentId, out var running)) running.Cancel();
    }

    private bool Holds(string contentId, NodeChecked check)
    {
        // Another version of the field may have a value again, which the check called unknown.
        if (ContentOf(contentId) is not { } content || content.FieldVersion != check.FieldVersion) return false;
        var now = SavedValues(contentId);
        var removed = RemovedSince(now, check.Held);
        return SameBut(now, check.Baseline, removed) || SameBut(now, check.Draft, removed);
    }

    private bool Unsaved(string contentId, NodeChecked check)
    {
        var now = SavedValues(contentId);
        return !SameBut(now, check.Draft, RemovedSince(now, check.Held));
    }

    /// <summary>
    /// The values the content's field no longer had then, which the content's values do not have now. In a translated
    /// language too: only a value the content holds shows as its translation.
    /// </summary>
    private static string[] RemovedSince(JsonElement now, HeldThen then) => [.. then.Values.Where(key => !now.TryGetProperty(key, out _))];

    /// <summary>Whether a content's values now are those from then, leaving aside the values removed since.</summary>
    private static bool SameBut(JsonElement now, JsonElement then, string[] removed) =>
        JsonElement.DeepEquals(now, removed.Length == 0 ? then
            : JsonSerializer.SerializeToElement(then.EnumerateObject().Where(p => !removed.Contains(p.Name)).ToDictionary(p => p.Name, p => p.Value)));

    /// <summary>The content's values as the studio shows them (an empty object when it has none).</summary>
    private JsonElement SavedValues(string contentId) =>
        ValueEditing.ValuesOf(Document, contentId) ?? JsonSerializer.SerializeToElement(new { });
}
