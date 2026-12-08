using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace soft.square.net.Module.ContentDesigner.Studio;

// What the Workflow panel reads from Content, Elsa and NewsRoom, as the signed-in user. Only the members it shows are
// declared, so a field another module adds to an answer does not appear here by itself, and this module needs none of
// their packages.

/// <summary>Elsa's trimmed timeline of the post's run (<c>GET /api/elsa/runs/{id}/timeline</c>).</summary>
public sealed record WorkflowTimeline(string RunId, string Status, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt,
    IReadOnlyList<WorkflowStep> Steps, bool Truncated, DateTimeOffset? EndsAt = null, bool Diagram = false);

/// <param name="Name">The name a workflow's author gave the step; null when it has none of its own.</param>
public sealed record WorkflowStep(string? Name, string? Type, string Kind, string Status, DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt, DateTimeOffset? DueAt = null);

/// <summary>A NewsRoom post project, as far as the panel's header shows it.</summary>
public sealed record WorkflowProject(Guid Id, string State, string PostKind, Guid SectionId, string? SectionPath,
    string? ProposalUnitPath, string ApprovedBy, int ApprovalNumber, string? StateReason, DateTimeOffset UpdatedAt,
    bool DraftPending = false, string? DraftError = null, string? SetupError = null, string? PressId = null,
    string? WorkflowDefinitionId = null, int? WorkflowDefinitionVersion = null, string? WorkflowName = null,
    string? WorkflowNameAr = null, DateTimeOffset? EndsAt = null, bool NeedsWorkflow = false);

/// <summary>The workflow a project from before workflows were chosen at approval would start: its unit's binding.</summary>
public sealed record WorkflowBindingInfo(string DefinitionId, int? DefinitionVersion, Guid BoundUnitId);

/// <summary>How the binding of such a project reads.</summary>
public enum BindingState { NotAsked, Bound, Unbound, Unreadable }

/// <summary>The header: shown only when NewsRoom itself gives the caller the project.</summary>
public sealed record WorkflowHeader(WorkflowProject Project, string SectionName, string ApprovedByName, string PostKindName,
    BindingState BindingState = BindingState.NotAsked, WorkflowBindingInfo? Binding = null, string? BoundOnName = null);

/// <summary>Where the post's run stands for this caller.</summary>
public enum RunAnswer
{
    /// <summary>The run's timeline is in <see cref="WorkflowSnapshot.Timeline"/>.</summary>
    Shown,

    /// <summary>Content names no run for the post.</summary>
    NoRun,

    /// <summary>Content does not show the caller this post.</summary>
    PostHidden,

    /// <summary>The post has a run, but its history is not given (not to this caller, or the module is not there).</summary>
    Unavailable,

    /// <summary>A module did not answer, or answered with a failure: nothing is known.</summary>
    Failed
}

public sealed record WorkflowSnapshot(RunAnswer Run, WorkflowTimeline? Timeline = null, WorkflowHeader? Header = null)
{
    /// <summary>The HTTP status of the call that failed; 0 when there was no answer.</summary>
    public int FailedStatus { get; init; }
}

/// <summary>
/// Reads the panel's three sources, each of which decides for itself what the caller may see: Content whether they see
/// the post (and its run's id), Elsa the trimmed timeline of that run and whether they may open its diagram, NewsRoom
/// the project. The panel adds no right and keeps nothing a later answer refuses. Names (the section, who approved, the
/// post kind) are read from the lists the caller may read, else a short id or the key shows.
/// </summary>
public sealed class WorkflowReader(HttpClient http, string language)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly bool _arabic = language.StartsWith("ar", StringComparison.OrdinalIgnoreCase);
    private Dictionary<Guid, UnitWire>? _units;
    private Dictionary<string, string>? _kinds;
    private readonly Dictionary<Guid, IReadOnlyList<MemberWire>> _members = [];

    public static string PostUrl(int postId) => FormattableString.Invariant($"api/content/posts/{postId}");

    public static string TimelineUrl(int postId, string runId) =>
        FormattableString.Invariant($"api/elsa/runs/{Uri.EscapeDataString(runId)}/timeline?record=content:post:{postId}");

    public static string ProjectsUrl(int postId) =>
        FormattableString.Invariant($"api/newsroom/projects?postId={postId}&page=1&pageSize=1");

    public static string BindingUrl(Guid projectId) => $"api/newsroom/projects/{projectId}/workflow";

    public const string UnitsUrl = "api/organization/local/units";
    public const string KindsUrl = "api/dynamicfields/catalog/root-post-fields";

    private sealed record PostWire(string? RunId);
    private sealed record ProjectsWire(IReadOnlyList<WorkflowProject>? Items);
    private sealed record UnitWire(Guid Id, string Path, string? NameEn, string? NameAr);
    private sealed record MemberWire(string Subject, string? DisplayName);
    private sealed record KindWire(string Key, string? Title);
    private sealed record Read<T>(T? Value, int Status) where T : class;

    /// <param name="newsRoom">
    /// False when the deployment is known to have no NewsRoom (the post's publish gate said <c>no-newsroom</c>): its project
    /// list is not asked for at all, so the browser shows no failed (404) request for a module that is not there.
    /// </param>
    public async Task<WorkflowSnapshot> ReadAsync(int postId, CancellationToken ct = default, bool newsRoom = true)
    {
        var header = newsRoom ? HeaderAsync(postId, ct) : Task.FromResult<WorkflowHeader?>(null);
        var run = await RunAsync(postId, ct);
        return run with { Header = await header };
    }

    private async Task<WorkflowSnapshot> RunAsync(int postId, CancellationToken ct)
    {
        var post = await GetAsync<PostWire>(PostUrl(postId), ct);
        if (post.Value is null)
            return Refused(post.Status)
                ? new(RunAnswer.PostHidden)
                : new(RunAnswer.Failed) { FailedStatus = post.Status };
        if (post.Value.RunId is not { Length: > 0 } runId) return new(RunAnswer.NoRun);

        var timeline = await GetAsync<WorkflowTimeline>(TimelineUrl(postId, runId), ct);
        if (timeline.Value is { Steps: not null } found) return new(RunAnswer.Shown, found);
        return Refused(timeline.Status)
            ? new(RunAnswer.Unavailable)
            : new(RunAnswer.Failed) { FailedStatus = timeline.Status };
    }

    private static bool Refused(int status) => status is 401 or 403 or 404;

    /// <summary>
    /// The header, or null: NewsRoom lists a post's projects only to those who may open them, so whoever gets none (not
    /// theirs to see, NewsRoom not installed, or no answer) sees no header, and nothing says which of these it was.
    /// </summary>
    private async Task<WorkflowHeader?> HeaderAsync(int postId, CancellationToken ct)
    {
        var list = await GetAsync<ProjectsWire>(ProjectsUrl(postId), ct);
        if (list.Value?.Items is not [var project, ..]) return null;

        await LoadNamesAsync(project, ct);
        var header = new WorkflowHeader(project, UnitPathName(project.SectionId), Person(project.ApprovedBy),
            _kinds?.GetValueOrDefault(project.PostKind) ?? project.PostKind);
        if (project.PressId is not null) return header;

        var binding = await GetAsync<WorkflowBindingInfo>(BindingUrl(project.Id), ct);
        if (binding.Value is { DefinitionId: not null } bound)
        {
            return header with
            {
                BindingState = BindingState.Bound, Binding = bound, BoundOnName = UnitPathName(bound.BoundUnitId)
            };
        }
        return header with { BindingState = binding.Status == 409 ? BindingState.Unbound : BindingState.Unreadable };
    }

    private async Task LoadNamesAsync(WorkflowProject project, CancellationToken ct)
    {
        if (_units is null && (await GetAsync<List<UnitWire>>(UnitsUrl, ct)).Value is { } units)
            _units = units.DistinctBy(u => u.Id).ToDictionary(u => u.Id);
        if (_kinds is null && (await GetAsync<List<KindWire>>(KindsUrl, ct)).Value is { } kinds)
            _kinds = kinds.Where(k => !string.IsNullOrWhiteSpace(k.Title)).DistinctBy(k => k.Key, StringComparer.Ordinal)
                .ToDictionary(k => k.Key, k => k.Title!, StringComparer.Ordinal);
        // As NewsRoom's own pane does: who approved is looked for among the members of the project's units, and their parents.
        foreach (var unit in UnitsOn(project.ProposalUnitPath).Concat(UnitsOn(project.SectionPath)).Distinct())
        {
            if (_members.ContainsKey(unit)) continue;
            if ((await GetAsync<List<MemberWire>>($"{UnitsUrl}/{unit}/members", ct)).Value is { } members)
                _members[unit] = members;
        }
    }

    private static IEnumerable<Guid> UnitsOn(string? path) =>
        (path ?? "").Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => Guid.TryParse(p, out var id) ? id : (Guid?)null).OfType<Guid>();

    private string UnitName(Guid id)
    {
        var unit = _units?.GetValueOrDefault(id);
        var name = _arabic ? First(unit?.NameAr, unit?.NameEn) : First(unit?.NameEn, unit?.NameAr);
        return name ?? id.ToString("N")[..8];
    }

    /// <summary>A unit with its parents ("News / Politics").</summary>
    private string UnitPathName(Guid id)
    {
        if (_units?.GetValueOrDefault(id) is not { } unit) return UnitName(id);
        var parts = UnitsOn(unit.Path).Where(_units.ContainsKey).Select(UnitName).ToList();
        return parts.Count == 0 ? UnitName(id) : string.Join(" / ", parts);
    }

    private string Person(string userId) =>
        _members.Values.SelectMany(m => m).FirstOrDefault(m => m.Subject == userId && !string.IsNullOrWhiteSpace(m.DisplayName))
            ?.DisplayName ?? (userId.Length > 8 ? userId[..8] : userId);

    private static string? First(params string?[] names) => names.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));

    private async Task<Read<T>> GetAsync<T>(string url, CancellationToken ct) where T : class
    {
        try
        {
            using var response = await http.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode) return new(null, (int)response.StatusCode);
            return new(await response.Content.ReadFromJsonAsync<T>(Json, ct), (int)response.StatusCode);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException ||
                                  (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return new(null, e is HttpRequestException { StatusCode: HttpStatusCode status } ? (int)status : 0);
        }
    }
}

/// <summary>The panel's words for what the modules answer in English or as ids.</summary>
public static class WorkflowText
{
    /// <summary>
    /// The built-in step types, by the activity's type name, with their English names (the translation keys). A type that
    /// is not here shows the name Elsa gave it.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> StepTypes = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Platform.AskUser"] = "Ask user",
        ["SoftSquare.Newsroom.RunFilePost"] = "File the post",
        ["SoftSquare.Newsroom.RunProduceContents"] = "Produce the contents",
        ["SoftSquare.Newsroom.RunContentTask"] = "Content task",
        ["SoftSquare.Newsroom.RunAssignReviewer"] = "Assign a reviewer",
        ["SoftSquare.Newsroom.RunPublishWhenDue"] = "Publish when due",
        ["SoftSquare.Newsroom.RunReleaseLocks"] = "Release the run's locks",
        ["SoftSquare.Newsroom.RunNotifyWriter"] = "Tell the writer",
        ["SoftSquare.Newsroom.AskToHandIn"] = "Ask the writer to hand in",
        ["SoftSquare.Newsroom.AskToReview"] = "Ask the reviewer",
        ["SoftSquare.Newsroom.AskToHandOver"] = "Ask to hand over the review",
        ["SoftSquare.Newsroom.AskToPublish"] = "Ask to publish",
        ["SoftSquare.Newsroom.AskToTakeDown"] = "Ask to take down",
        ["SoftSquare.Newsroom.FileContentInUnit"] = "File content in unit",
        ["SoftSquare.Newsroom.WorkInShift"] = "Work in shift",
        ["SoftSquare.Newsroom.ProduceContents"] = "Produce contents",
        ["SoftSquare.Newsroom.RouteToUnit"] = "Route to unit",
        ["SoftSquare.Newsroom.EnsurePostInUnitCategories"] = "Ensure post in unit categories",
        ["SoftSquare.Newsroom.WaitForRefiling"] = "Wait for refiling",
        ["SoftSquare.Newsroom.AssignInShift"] = "Assign in shift",
        ["SoftSquare.Newsroom.WaitForStage"] = "Wait for stage",
        ["SoftSquare.Newsroom.Deadline"] = "Deadline",
        ["SoftSquare.Newsroom.DeskReview"] = "Desk review",
        ["SoftSquare.Newsroom.PublishPost"] = "Publish post",
        ["SoftSquare.Newsroom.WaitForPublication"] = "Wait for publication",
        ["SoftSquare.Newsroom.Notify"] = "Notify",
        ["Elsa.Start"] = "Start",
        ["Elsa.End"] = "End",
        ["Elsa.Finish"] = "Finish",
        ["Elsa.Complete"] = "Complete",
        ["Elsa.Fault"] = "Fault",
        ["Elsa.If"] = "If",
        ["Elsa.Switch"] = "Switch",
        ["Elsa.FlowDecision"] = "Decision",
        ["Elsa.FlowSwitch"] = "Switch",
        ["Elsa.FlowFork"] = "Fork",
        ["Elsa.FlowJoin"] = "Join",
        ["Elsa.FlowNode"] = "Flow step",
        ["Elsa.Fork"] = "Fork",
        ["Elsa.Parallel"] = "Parallel",
        ["Elsa.For"] = "For",
        ["Elsa.ForEach"] = "For each",
        ["Elsa.ParallelForEach"] = "For each, in parallel",
        ["Elsa.While"] = "While",
        ["Elsa.Break"] = "Break",
        ["Elsa.SetName"] = "Set name",
        ["Elsa.SetOutput"] = "Set output",
        ["Elsa.SetVariable"] = "Set variable",
        ["Elsa.Correlate"] = "Correlate",
        ["Elsa.WriteLine"] = "Write line",
        ["Elsa.Event"] = "Wait for an event",
        ["Elsa.Delay"] = "Delay",
        ["Elsa.StartAt"] = "Start at",
        ["Elsa.Timer"] = "Timer",
        ["Elsa.Cron"] = "Schedule (cron)"
    };

    /// <summary>The statuses of a run and of a step.</summary>
    internal static readonly IReadOnlyDictionary<string, string> Statuses = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["waiting"] = "waiting", ["running"] = "running", ["completed"] = "completed", ["cancelled"] = "cancelled",
        ["faulted"] = "faulted"
    };

    /// <summary>A step's kind in the UI's language: ours for a built-in type, else the name Elsa gave.</summary>
    public static string Kind(WorkflowStep step) =>
        step.Type is { } type && StepTypes.TryGetValue(type, out var name) ? L[name] : step.Kind;

    public static string Status(string status) => Statuses.TryGetValue(status, out var name) ? L[name] : status;

    public static string StatusClass(string status) => status switch
    {
        "completed" => "cd-stage cd-stage--done",
        "waiting" => "cd-stage cd-stage--review",
        "running" => "cd-stage cd-stage--work",
        "faulted" or "cancelled" => "cd-stage cd-stage--back",
        _ => "cd-stage"
    };

    public static string When(DateTimeOffset at) => at.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}
