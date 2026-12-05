using System.Globalization;
using System.Text.Json;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>Which JSON the "Raw" tab compares.</summary>
public enum RawSubject { Content, Design }

/// <summary>What a restore from the diff window did: each part on its own, with the reason when a part failed.</summary>
public sealed record RestoreOutcome(bool ContentRestored, bool DesignRestored, string? Error);

/// <summary>
/// The revision diff window's state (R3): two sides of a post's content (Content's revisions, R1) and two sides of its
/// design (this module's design revisions, R2), the structured diff of each, the raw JSON of each side for Monaco's diff,
/// and a restore of the older side of the content, the design or both, always as new revisions through each module's own
/// API (so its rights, locks, versions and pipeline apply).
/// <para>
/// Sides are named as the two APIs name them: a revision number, <c>working</c> or <c>published</c> for the content;
/// a revision number, <c>draft</c> or <c>published</c> for the design. The two diffs differ in shape (Content says
/// <c>identical</c> and <c>label</c>, the design diff <c>changed</c> and <c>source</c>); <see cref="SideName"/> and the
/// window read both the same way.
/// </para>
/// </summary>
public sealed class RevisionCompare(int postId, ContentRevisions content, Func<ContentDesignerClient> design, Func<Exception, string> describe,
    Func<int, StudioSession?>? openStudio = null)
{
    public const string Working = "working", Draft = "draft", Published = "published";

    private static readonly JsonSerializerOptions Indented = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly Dictionary<(RawSubject, string), string> _raw = [];

    public int PostId { get; } = postId;

    /// <summary>The content's older and newer side.</summary>
    public string ContentFrom { get; set; } = Working;
    public string ContentTo { get; set; } = Working;

    /// <summary>The design's older and newer side.</summary>
    public string DesignFrom { get; set; } = Draft;
    public string DesignTo { get; set; } = Draft;

    public ContentRevisionList? ContentList { get; private set; }
    public string? ContentListError { get; private set; }

    public IReadOnlyList<DesignRevisionDto> DesignRevisions { get; private set; } = [];
    public bool HasPublishedDesign { get; private set; }
    public bool HasDesign { get; private set; }
    public string? DesignListError { get; private set; }

    /// <summary>The design's version as last read: a design restore sends it (409 when it changed meanwhile).</summary>
    public int? DesignVersion { get; private set; }

    /// <summary>Whether the user may arrange the post's design (and so restore a design revision).</summary>
    public bool CanArrange { get; private set; }

    public ContentDiff? Content { get; private set; }
    public string? ContentError { get; private set; }
    public DesignDiffDto? Design { get; private set; }
    public string? DesignError { get; private set; }

    /// <summary>Whether a restore from this window brought the content or the design back (the caller reloads what it shows).</summary>
    public bool ContentRestored { get; private set; }
    public bool DesignRestored { get; private set; }

    /// <summary>The older content side's revision number, when it is a stored revision (only those can be restored).</summary>
    public int? ContentFromNumber => Number(ContentFrom);

    /// <summary>The older design side's revision number, when it is a stored revision.</summary>
    public int? DesignFromNumber => Number(DesignFrom);

    private StudioSession? Studio => openStudio?.Invoke(PostId);

    public bool CanRestoreContent =>
        ContentList is { CanRestore: true } && ContentFromNumber is not null && Content is { Identical: false };

    public bool CanRestoreDesign =>
        CanArrange && DesignFromNumber is { } number && Design is { Changed: true }
        && Studio is not { Locked: true }
        && DesignRevisions.FirstOrDefault(r => r.Number == number) is not { Current: true };

    /// <summary>
    /// Reads both lists and sets the sides: the ones given, else the defaults (content: published, else the revision
    /// before now, against now; design: published, else the revision before the newest, against the draft). With
    /// <paramref name="pairDesign"/> and no design side given, the design's older side is the design revision of the
    /// content side's time.
    /// </summary>
    public async Task LoadAsync(string? contentFrom = null, string? contentTo = null, string? designFrom = null, string? designTo = null,
        bool pairDesign = true, CancellationToken ct = default)
    {
        await Task.WhenAll(LoadContentListAsync(ct), LoadDesignListAsync(ct));

        ContentTo = Pick(contentTo) ?? Working;
        ContentFrom = Pick(contentFrom) ?? DefaultContentFrom();
        DesignTo = Pick(designTo) ?? Draft;
        DesignFrom = Pick(designFrom)
            ?? (pairDesign && TimeOfContentSide(ContentFrom) is { } at && DesignSideAt(at) is { } paired ? paired : DefaultDesignFrom());
    }

    /// <summary>Compares both pairs of sides (each on its own: a refusal of one leaves the other).</summary>
    public Task CompareAsync(CancellationToken ct = default) => Task.WhenAll(CompareContentAsync(ct), CompareDesignAsync(ct));

    /// <summary>The design revision that was the draft at <paramref name="at"/>: the newest made at or before it.</summary>
    public string? DesignSideAt(DateTimeOffset at) =>
        DesignRevisions.Where(r => r.At <= at).OrderByDescending(r => r.Number).FirstOrDefault()?.Number.ToString(CultureInfo.InvariantCulture);

    /// <summary>When a content side was written: a revision's time; the latest revision's for <c>working</c> or <c>published</c>.</summary>
    public DateTimeOffset? TimeOfContentSide(string side)
    {
        if (ContentList is null) return null;
        if (Number(side) is { } number) return ContentList.Revisions.FirstOrDefault(r => r.Revision == number)?.At;
        return side == Published ? ContentList.Revisions.FirstOrDefault(r => r.Live)?.At : null;
    }

    /// <summary>
    /// The pretty-printed JSON of both sides of the content or the design, for Monaco's diff. The content is the tree
    /// Content's diff compares (the root and every content with values and style); the design is its four views.
    /// </summary>
    public async Task<(string Before, string After)> RawAsync(RawSubject subject, CancellationToken ct = default)
    {
        var (from, to) = subject == RawSubject.Content ? (ContentFrom, ContentTo) : (DesignFrom, DesignTo);
        var before = await RawSideAsync(subject, from, ct);
        var after = await RawSideAsync(subject, to, ct);
        return (before, after);
    }

    /// <summary>
    /// Brings back the older side of the content, the design or both, each as a new revision. The content goes first; the
    /// design only after it succeeded, so a refusal never leaves the design restored on its own when both were asked for.
    /// With the post open in the studio, the design restore goes through the studio (unsaved edits are saved first, so they
    /// stay in the history) and the studio reads the restored content again.
    /// </summary>
    public async Task<RestoreOutcome> RestoreAsync(bool restoreContent, bool restoreDesign, CancellationToken ct = default)
    {
        var contentDone = false;
        var designDone = false;
        try
        {
            if (restoreContent)
            {
                if (!CanRestoreContent || ContentFromNumber is not { } revision || ContentList is null)
                    return new RestoreOutcome(false, false, L["This content side cannot be restored: choose a stored revision as the older side."]);
                await content.RestoreAsync(PostId, ContentList.Version, revision, ct);
                contentDone = ContentRestored = true;
                if (Studio is { } studio) await studio.ReloadPostAsync();
            }

            if (restoreDesign)
            {
                if (!CanRestoreDesign || DesignFromNumber is not { } number)
                    return new RestoreOutcome(contentDone, false, L["This design side cannot be restored: choose a stored revision as the older side."]);
                if (Studio is { } studio)
                {
                    if (!await studio.RestoreRevisionAsync(number))
                        return new RestoreOutcome(contentDone, false, studio.Error ?? L["The studio did not restore the design."]);
                }
                else
                {
                    await design().RestoreDesignRevisionAsync(PostId, number, new RestoreRequest { Version = DesignVersion ?? 0 }, ct);
                }
                designDone = DesignRestored = true;
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return new RestoreOutcome(contentDone, designDone, describe(e));
        }
        finally
        {
            if (contentDone || designDone)
            {
                _raw.Clear();
                await Task.WhenAll(LoadContentListAsync(ct), LoadDesignListAsync(ct));
                await CompareAsync(ct);
            }
        }
        return new RestoreOutcome(contentDone, designDone, null);
    }

    /// <summary>A side as people read it: "Now", "Published", "Draft", "Revision 3".</summary>
    public static string SideName(string side) => side switch
    {
        Working => L["Now (working version)"],
        Draft => L["The draft"],
        Published => L["Published"],
        _ => L["Revision {0}", side]
    };

    private async Task LoadContentListAsync(CancellationToken ct)
    {
        try
        {
            ContentList = await content.ListAsync(PostId, ct);
            ContentListError = null;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            ContentList = null;
            ContentListError = describe(e);
        }
    }

    private async Task LoadDesignListAsync(CancellationToken ct)
    {
        try
        {
            var api = design();
            var post = await api.GetDesignAsync(PostId, ct);
            HasDesign = true;
            DesignVersion = post.Version;
            HasPublishedDesign = post.Published is not null;
            var page = await api.ListDesignRevisionsAsync(PostId, 1, 100, ct);
            DesignRevisions = [.. page.Items];
            try
            {
                CanArrange = (await api.GetPostRightsAsync(PostId, ct)).CanArrange;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                CanArrange = false; // no answer: no restore offered; the API would decide anyway
            }
            DesignListError = null;
        }
        catch (ContentDesignerApiException missing) when (missing.StatusCode == 404)
        {
            HasDesign = false; // the post has no design yet: only its content can be compared
            DesignRevisions = [];
            DesignListError = null;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            HasDesign = false;
            DesignRevisions = [];
            DesignListError = describe(e);
        }
    }

    private async Task CompareContentAsync(CancellationToken ct)
    {
        try
        {
            Content = ContentList is null && ContentListError is not null ? null : await content.DiffAsync(PostId, ContentFrom, ContentTo, ct);
            ContentError = Content is null ? ContentListError : null;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Content = null;
            ContentError = describe(e);
        }
    }

    private async Task CompareDesignAsync(CancellationToken ct)
    {
        if (!HasDesign)
        {
            Design = null;
            DesignError = DesignListError;
            return;
        }
        try
        {
            Design = await design().DiffDesignAsync(PostId, DesignFrom, DesignTo, ct);
            DesignError = null;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Design = null;
            DesignError = describe(e);
        }
    }

    private async Task<string> RawSideAsync(RawSubject subject, string side, CancellationToken ct)
    {
        if (_raw.TryGetValue((subject, side), out var cached)) return cached;
        object? value;
        if (subject == RawSubject.Content)
        {
            var tree = await content.TreeAsync(PostId, side, ct);
            value = tree.ValueKind == JsonValueKind.Object && tree.TryGetProperty("root", out var root) ? root : tree;
        }
        else
        {
            var api = design();
            if (Number(side) is { } number) value = (await api.GetDesignRevisionAsync(PostId, number, ct)).Views;
            else
            {
                var post = await api.GetDesignAsync(PostId, ct);
                value = side == Published ? post.Published?.Views : post.Draft;
            }
        }
        var json = value is null ? "null" : JsonSerializer.Serialize(value, value.GetType(), Indented);
        return _raw[(subject, side)] = json;
    }

    private string DefaultContentFrom()
    {
        if (ContentList is null) return Working;
        if (ContentList.HasLive) return Published;
        return ContentList.Revisions.FirstOrDefault(r => !r.Latest)?.Revision.ToString(CultureInfo.InvariantCulture) ?? Working;
    }

    private string DefaultDesignFrom()
    {
        if (HasPublishedDesign) return Published;
        return DesignRevisions.Skip(1).FirstOrDefault()?.Number.ToString(CultureInfo.InvariantCulture) ?? Draft;
    }

    private static string? Pick(string? side) => string.IsNullOrWhiteSpace(side) ? null : side.Trim().ToLowerInvariant();

    private static int? Number(string side) =>
        int.TryParse(side, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;
}
