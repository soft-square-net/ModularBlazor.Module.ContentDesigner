using System.Text.Json;

// A copy of the studio contract of ModularBlazor.Abstractions (Platform PR #126, soft.square.net.ModularBlazor.Abstractions.Shell),
// kept here until the Platform package that has it (0.x-preview.21 or later) is published. Moving to that package is
// mechanical: delete this file and OpenStudios.cs, use the Platform's namespace (soft.square.net.ModularBlazor.Abstractions.Shell)
// in StudioHandle.cs, and register through the host's injected IStudioHandles in Pages/Studio.razor.
// Keep it identical to the Platform's: other modules will code against that one.

namespace soft.square.net.Module.ContentDesigner.Studio.Handles;

/// <summary>
/// The studio sessions open in this browser tab, so another module's dock panel (DockPanelAttribute) can act
/// on the design it sits beside without referencing the studio's module: the AI Assistant suggests a layout, Search's
/// "Related" places a block. A studio registers a handle for each item it opens and disposes it when the item closes.
/// <code>
/// // in a contributed panel ([Parameter] ContributionContext Context: the studio's context key and value)
/// var studio = StudioHandles.Find("contentdesigner", Context.Value);
/// var result = await studio!.ApplyLayoutAsync(studio.View, [StudioLayoutOp.Hide("part-7")], new() { Label = "Hide byline", Source = "Module.Ai" });
/// if (!result.Applied) Snackbar.Add(result.Reason);
/// </code>
/// </summary>
public interface IStudioHandles
{
    /// <summary>The open session of a studio (e.g. "contentdesigner") for an item (its context value, e.g. a post id), or null.</summary>
    IStudioHandle? Find(string studio, string contextValue);

    /// <summary>The open sessions of a studio, in the order they were registered.</summary>
    IReadOnlyList<IStudioHandle> Open(string studio);

    /// <summary>
    /// Registers a session (the studio does this when it opens an item). Disposing the result removes it. A second
    /// registration for the same studio and context value replaces the first.
    /// </summary>
    IDisposable Register(IStudioHandle handle);

    /// <summary>Raised when a session is registered or removed.</summary>
    event Action? Changed;
}

/// <summary>
/// One open studio session as other modules see it: what it shows and the few actions they may take on its design.
/// Values (text, SEO, dates) are deliberately absent: they are saved through the content's own API, with its rights and
/// version, never through the studio's Undo.
/// </summary>
public interface IStudioHandle
{
    /// <summary>The studio's key ("contentdesigner").</summary>
    string Studio { get; }

    /// <summary>The kind of item open ("content.post").</summary>
    string ContextKey { get; }

    /// <summary>The item's id ("42").</summary>
    string ContextValue { get; }

    /// <summary>The view being designed (<see cref="StudioViews"/>: "desktop", "tablet", "mobile", "amp").</summary>
    string View { get; }

    /// <summary>The culture of the content shown ("ar", "en"): the post's language or translation, not the UI's.</summary>
    string Culture { get; }

    /// <summary>The selected part's id, or null when nothing is selected.</summary>
    string? Selection { get; }

    /// <summary>The design's revision in this session: it grows with every change (an edit, Undo, Redo, a reload).</summary>
    long Revision { get; }

    /// <summary>Raised when <see cref="View"/>, <see cref="Culture"/>, <see cref="Selection"/>, the design or its problems change.</summary>
    event Action? Changed;

    /// <summary>
    /// The problems and warnings of the last check and of the content's refusals, kept apart by
    /// <see cref="StudioProblem.Severity"/>. With <paramref name="selection"/>: those of that part and inside it.
    /// </summary>
    IReadOnlyList<StudioProblem> Problems(string? selection = null);

    /// <summary>
    /// Applies layout operations to <paramref name="view"/> as one Undo step, all or nothing. Refused, with a reason, when
    /// the user may not arrange the item, when <see cref="StudioLayoutOptions.BaseRevision"/> is no longer the revision,
    /// when an operation does not fit the design or is not one the studio knows. Never throws for a refusal.
    /// </summary>
    Task<StudioLayoutResult> ApplyLayoutAsync(string view, IReadOnlyList<StudioLayoutOp> ops, StudioLayoutOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>Selects a part (null clears the selection); false when the design has no such part.</summary>
    bool Select(string? partId);

    /// <summary>Checks the design again (the studio's check report); <see cref="Problems"/> then holds the result.</summary>
    Task CheckAsync(CancellationToken cancellationToken = default);
}

/// <summary>The views a studio designs. A studio may have others; these are the Content Designer's.</summary>
public static class StudioViews
{
    public const string Desktop = "desktop";
    public const string Tablet = "tablet";
    public const string Mobile = "mobile";
    public const string Amp = "amp";
}

/// <summary>Whether a <see cref="StudioProblem"/> blocks publishing.</summary>
public enum StudioProblemSeverity
{
    /// <summary>Blocks publishing (a required value missing, a block that cannot render).</summary>
    Problem,

    /// <summary>Worth fixing, does not block (contrast, a long title, a missing alt text that is not required).</summary>
    Warning,
}

/// <summary>A problem or warning of the open design.</summary>
/// <param name="Code">A stable code ("required", "contrast", "content.refused").</param>
/// <param name="Message">For the user, in the UI's language.</param>
/// <param name="Severity">Problem (blocks publishing) or warning.</param>
/// <param name="PartId">The part it is about, when it is about one.</param>
/// <param name="Path">Where in the part or the content (a JSON pointer such as "/seo/description"), when known.</param>
/// <param name="Source">Who found it: <c>check</c> (the studio's check report) or <c>content</c> (the content's refusal).</param>
public sealed record StudioProblem(string Code, string Message, StudioProblemSeverity Severity, string? PartId = null, string? Path = null,
    string Source = "check");

/// <summary>
/// One layout operation. The vocabulary is small and open (<see cref="StudioLayoutOps"/>); a studio refuses one it does not
/// know (<see cref="StudioLayoutRefusals.Unsupported"/>). Part ids are the studio's own, as <see cref="IStudioHandle.Selection"/>
/// and <see cref="StudioProblem.PartId"/> give them.
/// </summary>
/// <param name="Kind">One of <see cref="StudioLayoutOps"/>.</param>
/// <param name="Target">The part it acts on (null for <see cref="StudioLayoutOps.Insert"/>).</param>
/// <param name="Parent">Move and insert: the container to place into.</param>
/// <param name="Index">Move and insert: the position in the container (null: at the end).</param>
/// <param name="Value">Span: a number; token: <c>{ "property": "color", "token": "accent" }</c>; insert: the new part (e.g. <c>{ "template": "related-links", "data": {...} }</c>).</param>
public sealed record StudioLayoutOp(string Kind, string? Target = null, string? Parent = null, int? Index = null, JsonElement? Value = null)
{
    public static StudioLayoutOp Move(string target, string parent, int? index = null) => new(StudioLayoutOps.Move, target, parent, index);
    public static StudioLayoutOp Hide(string target) => new(StudioLayoutOps.Hide, target);
    public static StudioLayoutOp Show(string target) => new(StudioLayoutOps.Show, target);
    public static StudioLayoutOp Span(string target, int span) => new(StudioLayoutOps.Span, target, Value: JsonSerializer.SerializeToElement(span));
    public static StudioLayoutOp Token(string target, string property, string token) =>
        new(StudioLayoutOps.Token, target, Value: JsonSerializer.SerializeToElement(new { property, token }));
    public static StudioLayoutOp Insert(string parent, int? index, JsonElement part) => new(StudioLayoutOps.Insert, null, parent, index, part);
    public static StudioLayoutOp Remove(string target) => new(StudioLayoutOps.Remove, target);
}

/// <summary>The layout operation kinds (<see cref="StudioLayoutOp.Kind"/>).</summary>
public static class StudioLayoutOps
{
    /// <summary>Moves a part into a container at a position.</summary>
    public const string Move = "move";

    /// <summary>Hides a part in the view (it stays in the design and in other views).</summary>
    public const string Hide = "hide";

    /// <summary>Shows a part hidden in the view.</summary>
    public const string Show = "show";

    /// <summary>Sets a part's width in grid columns.</summary>
    public const string Span = "span";

    /// <summary>Sets a style property to one of the theme's pinned tokens (never a raw value).</summary>
    public const string Token = "token";

    /// <summary>Inserts a new part (a block template, a placement) into a container.</summary>
    public const string Insert = "insert";

    /// <summary>Removes a part from the design.</summary>
    public const string Remove = "remove";

    public static readonly IReadOnlyList<string> All = [Move, Hide, Show, Span, Token, Insert, Remove];
}

/// <summary>How an <see cref="IStudioHandle.ApplyLayoutAsync"/> call is recorded and checked.</summary>
public sealed record StudioLayoutOptions
{
    /// <summary>The Undo step's label ("Apply AI layout"); the studio's own label when null.</summary>
    public string? Label { get; init; }

    /// <summary>The module asking ("Module.Ai"), shown in the history and logs.</summary>
    public string? Source { get; init; }

    /// <summary>
    /// The <see cref="IStudioHandle.Revision"/> the operations were computed on. When set and the design has changed since,
    /// the call is refused (<see cref="StudioLayoutRefusals.Stale"/>), so a suggestion made on an older design is not
    /// applied to a newer one.
    /// </summary>
    public long? BaseRevision { get; init; }
}

/// <summary>Why a layout was refused (<see cref="StudioLayoutResult.Code"/>).</summary>
public static class StudioLayoutRefusals
{
    /// <summary>The user may not arrange this item (no design right, the item is locked or published-only).</summary>
    public const string Forbidden = "forbidden";

    /// <summary>The design changed since <see cref="StudioLayoutOptions.BaseRevision"/>.</summary>
    public const string Stale = "stale";

    /// <summary>An operation does not fit the design (an unknown part, a container that cannot hold it, a token that is not pinned).</summary>
    public const string Invalid = "invalid";

    /// <summary>The studio does not know an operation kind, or the view.</summary>
    public const string Unsupported = "unsupported";

    /// <summary>The studio is saving or loading; try again.</summary>
    public const string Busy = "busy";
}

/// <summary>How an <see cref="IStudioHandle.ApplyLayoutAsync"/> call ended.</summary>
/// <param name="Applied">True: every operation was applied as one Undo step.</param>
/// <param name="Code">When refused: one of <see cref="StudioLayoutRefusals"/>.</param>
/// <param name="Reason">When refused: why, for the user, in the UI's language.</param>
/// <param name="Revision">The design's revision after the call.</param>
public sealed record StudioLayoutResult(bool Applied, string? Code, string? Reason, long Revision)
{
    public static StudioLayoutResult Done(long revision) => new(true, null, null, revision);

    public static StudioLayoutResult Refused(string code, string reason, long revision) => new(false, code, reason, revision);
}

/// <summary>
/// The host's <see cref="IStudioHandles"/>: an in-memory list per browser tab (scoped). Dependency free, so tests can use it.
/// </summary>
public sealed class StudioHandleRegistry : IStudioHandles
{
    private readonly List<IStudioHandle> _handles = [];
    private readonly Lock _gate = new();

    public IStudioHandle? Find(string studio, string contextValue)
    {
        lock (_gate)
            return _handles.LastOrDefault(h => Same(h.Studio, studio) && string.Equals(h.ContextValue, contextValue, StringComparison.Ordinal));
    }

    public IReadOnlyList<IStudioHandle> Open(string studio)
    {
        lock (_gate)
            return _handles.Where(h => Same(h.Studio, studio)).ToList();
    }

    public IDisposable Register(IStudioHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        ArgumentException.ThrowIfNullOrWhiteSpace(handle.Studio);
        ArgumentException.ThrowIfNullOrWhiteSpace(handle.ContextValue);
        lock (_gate)
        {
            _handles.RemoveAll(h => Same(h.Studio, handle.Studio) && string.Equals(h.ContextValue, handle.ContextValue, StringComparison.Ordinal));
            _handles.Add(handle);
        }
        Changed?.Invoke();
        return new Registration(this, handle);
    }

    public event Action? Changed;

    private void Remove(IStudioHandle handle)
    {
        bool removed;
        lock (_gate) removed = _handles.Remove(handle);
        if (removed) Changed?.Invoke();
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private sealed class Registration(StudioHandleRegistry owner, IStudioHandle handle) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) owner.Remove(handle);
        }
    }
}
