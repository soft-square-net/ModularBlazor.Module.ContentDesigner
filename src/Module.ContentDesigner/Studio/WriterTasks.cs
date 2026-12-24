using System.Text.Json;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;
using RenderBlock = soft.square.net.ContentDesigner.Rendering.Model.RenderBlock;
using RenderDocument = soft.square.net.ContentDesigner.Rendering.Model.RenderDocument;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>Where a Writer task stands: still to do, done, has a problem to fix, or optional and not started.</summary>
public enum WriterTaskState { Todo, Done, Attention, Optional }

/// <summary>
/// One step of the Writer's task rail (Studio layout plan, S4). <see cref="Part"/> is the canvas part a click selects;
/// <see cref="Pane"/> the pane it shows instead (SEO, the checklist) when the step has no single part.
/// </summary>
public sealed record WriterTask(string Id, WriterTaskState State, string? Part, string? Pane, int Errors, int Warnings);

/// <summary>
/// The Writer's steps, derived from the post as the studio holds it and from the checks it already runs (the same
/// problems the Problems pane lists): headline and summary, body, media, SEO basics, ready to send. No second set of
/// checks: a step needs attention when a problem points at its parts, and "ready to send" is the last Check's answer.
/// </summary>
public static class WriterTasks
{
    public const string Headline = "headline", Body = "body", Media = "media", Seo = "seo", Ready = "ready";

    /// <summary>The steps in the order a writer works through them.</summary>
    public static readonly IReadOnlyList<string> Order = [Headline, Body, Media, Seo, Ready];

    private static readonly HashSet<string> BodyBlocks = new(StringComparer.Ordinal)
    {
        "block.body", "block.heading", "block.text", "block.paragraph", "block.quote", "block.list"
    };

    private static readonly HashSet<string> MediaBlocks = new(StringComparer.Ordinal)
    {
        "block.image", "block.video", "block.gallery", "block.audio"
    };

    /// <summary>Whether a problem is about the page's SEO (the SEO module's checks use codes that start with "seo").</summary>
    public static bool IsSeo(StudioProblem problem) => problem.Code.StartsWith("seo", StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<WriterTask> Build(RenderDocument? document, DViews? views, IReadOnlyList<StudioProblem> problems,
        bool checkedOnce, bool stale, IReadOnlyCollection<string>? requiredTexts = null)
    {
        // The problems by step: SEO ones first, then the part each points at.
        var byTask = Order.ToDictionary(id => id, _ => new List<StudioProblem>(), StringComparer.Ordinal);
        foreach (var problem in problems)
        {
            if (IsSeo(problem)) { byTask[Seo].Add(problem); continue; }
            if (ProblemTargets.Of(problem, views, document) is { } target && TaskOf(document, target.Id) is { } id) byTask[id].Add(problem);
        }
        int Errors(string id) => byTask[id].Count(p => p.Severity == ProblemSeverity.Error);
        int Warnings(string id) => byTask[id].Count(p => p.Severity != ProblemSeverity.Error);
        WriterTaskState Of(string id, bool done, bool optional = false) =>
            byTask[id].Count > 0 ? WriterTaskState.Attention : done ? WriterTaskState.Done : optional ? WriterTaskState.Optional : WriterTaskState.Todo;

        // Every block of the post, the ones inside a body too; the body block itself holds none of the text.
        var contents = Flatten(document?.Contents ?? []).ToList();
        var bodies = contents.Where(c => BodyBlocks.Contains(c.FieldKey) && c.FieldKey != "block.body").ToList();
        var medias = contents.Where(c => MediaBlocks.Contains(c.FieldKey)).ToList();
        var written = bodies.FirstOrDefault(c => HasText(c.Content)) is not null;
        var emptyBody = bodies.FirstOrDefault(c => !HasText(c.Content));
        // The headline step is done when the headline and every other required text of the post (its summary) has text.
        var headlineDone = document is not null && HasText(document.Root, "headline")
            && (requiredTexts ?? []).All(key => key == "headline" || HasText(document.Root, key));

        var allErrors = problems.Count(p => p.Severity == ProblemSeverity.Error);
        var ready = checkedOnce && !stale && allErrors == 0;
        return
        [
            new(Headline, Of(Headline, headlineDone), "prop:headline", null, Errors(Headline), Warnings(Headline)),
            new(Body, Of(Body, written), (emptyBody ?? bodies.FirstOrDefault()) is { } b ? "content:" + b.Id : null, null, Errors(Body), Warnings(Body)),
            new(Media, Of(Media, medias.Count > 0, optional: medias.Count == 0), medias.FirstOrDefault() is { } m ? "content:" + m.Id : null, null,
                Errors(Media), Warnings(Media)),
            new(Seo, Of(Seo, checkedOnce && !stale), null, "seo", Errors(Seo), Warnings(Seo)),
            new(Ready, allErrors > 0 ? WriterTaskState.Attention : ready ? WriterTaskState.Done : WriterTaskState.Todo, null, "checklist", allErrors,
                problems.Count - allErrors),
        ];
    }

    private static IEnumerable<RenderBlock> Flatten(IEnumerable<RenderBlock> blocks) =>
        blocks.SelectMany(b => Flatten(b.Children ?? []).Prepend(b));

    /// <summary>The step a part belongs to: the post's own values to Headline, a media block to Media, a body block (or one inside a body) to Body.</summary>
    private static string? TaskOf(RenderDocument? document, string part)
    {
        if (part.StartsWith("prop:", StringComparison.Ordinal)) return Headline;
        if (!part.StartsWith("content:", StringComparison.Ordinal) || document is null) return null;
        if (StudioThumbs.Block(document, part["content:".Length..]) is not { } block) return null;
        if (MediaBlocks.Contains(block.FieldKey)) return Media;
        if (BodyBlocks.Contains(block.FieldKey)) return Body;
        var top = NestedBlocks.TopPart(document, part);
        return StudioThumbs.Block(document, top["content:".Length..]) is { } holder && BodyBlocks.Contains(holder.FieldKey) ? Body : null;
    }

    private static bool HasText(JsonElement values, string key = "text") =>
        values.ValueKind == JsonValueKind.Object && values.TryGetProperty(key, out var v)
        && (IsText(v) || v.ValueKind == JsonValueKind.Array && v.EnumerateArray().Any(IsText)); // a list of texts: the authors

    private static bool IsText(JsonElement v) => v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString());
}

/// <summary>One line of the "Ready to send" checklist: a problem as a task the writer can act on.</summary>
public sealed record WriterCheckItem(bool Blocking, string Message, ProblemTarget? Target, string Code)
{
    /// <summary>Whether «Fix» can jump somewhere: the problem points at a part.</summary>
    public bool CanFix => Target is not null;
}

/// <summary>
/// The "Ready to send" checklist: a presenter over the studio's problems (not a second set of checks). Errors are
/// <see cref="Blocking"/> (they stop publishing), warnings are <see cref="Advisory"/> (they do not). Blocking lines come first.
/// </summary>
public sealed record WriterChecklist(IReadOnlyList<WriterCheckItem> Items, bool Checked, bool Stale)
{
    public int Blocking => Items.Count(i => i.Blocking);
    public int Advisory => Items.Count(i => !i.Blocking);

    /// <summary>Checked, up to date and nothing blocks: ready to send.</summary>
    public bool Ready => Checked && !Stale && Blocking == 0;

    public static WriterChecklist Build(IReadOnlyList<StudioProblem> problems, DViews? views, RenderDocument? document, bool checkedOnce, bool stale) =>
        new([.. problems
            .Select(p => new WriterCheckItem(p.Severity == ProblemSeverity.Error, p.Message, ProblemTargets.Of(p, views, document), p.Code))
            .OrderByDescending(i => i.Blocking).ThenBy(i => i.Message, StringComparer.Ordinal)], checkedOnce, stale);
}
