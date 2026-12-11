using soft.square.net.ContentDesigner.Rendering.Model;
using System.Globalization;
using System.Text.Json;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using DesignProblem = soft.square.net.Module.ContentDesigner.Studio.StudioProblem;
using ShellProblem = soft.square.net.ModularBlazor.Abstractions.Shell.StudioProblem;
using ProblemSeverity = soft.square.net.WebApi.Modules.ContentDesigner.Client.ProblemSeverity;

namespace soft.square.net.Module.ContentDesigner.Studio.Handles;

/// <summary>
/// The open post's studio session as other modules see it (C1): the view, the post's culture, the selection, the design's
/// revision and its problems, and layout operations applied as one Undo step. Values are not here: they are saved through
/// Content's API, with its rights and version.
/// </summary>
public sealed class StudioHandle : IStudioHandle, IStudioDesignView, IStudioCommits, IDisposable
{
    private readonly StudioSession _session;
    private Seen _seen;
    private long _revision;

    private readonly record struct Seen(string View, string? Culture, string? Selection, DViews? Views, object? Report, int Refusals, int Checks, string External);

    public StudioHandle(StudioSession session)
    {
        _session = session;
        _seen = Snapshot();
        _session.Changed += OnSessionChanged;
    }

    public string Studio => StudioKeys.Studio;

    public string ContextKey => StudioKeys.Post;

    public string ContextValue => _session.PostId.ToString(CultureInfo.InvariantCulture);

    public string View => ViewKey(_session.View);

    /// <summary>The post's language, or the translation the studio shows; empty until the post is read.</summary>
    public string Culture => _session.Culture ?? "";

    public string? Selection => _session.Selected;

    public long Revision => _revision;

    public event Action? Changed;

    /// <summary>Raised after the server accepted a save, publish or unpublish made in this session (<see cref="StudioSession.Commit"/>).</summary>
    public event Action<StudioCommit>? Committed;

    /// <summary>
    /// Tells each listener of <see cref="Committed"/>. A listener that throws is skipped: another module's mistake must not
    /// turn a save the server accepted into a failure here.
    /// </summary>
    internal void Raise(StudioCommit commit)
    {
        if (Committed is not { } listeners) return;
        foreach (var listener in listeners.GetInvocationList().Cast<Action<StudioCommit>>())
        {
            try { listener(commit); }
            catch (Exception) { /* the other module's own fault */ }
        }
    }

    /// <summary>The contract's view key ("mobile") of a studio view ("Mobile").</summary>
    public static string ViewKey(string view) => view.ToLowerInvariant();

    /// <summary>The studio view ("Mobile") of a contract view key ("mobile"); null when the studio has no such view.</summary>
    public static string? StudioView(string key) =>
        Views.All.FirstOrDefault(v => string.Equals(v, key, StringComparison.OrdinalIgnoreCase));

    private Seen Snapshot() =>
        new(_session.View, _session.Culture, _session.Selected, _session.Views, _session.Report, _session.Refusals.All.Count, _session.NodeChecksVersion,
            _session.ExternalProblems is null ? "" : string.Join("|", _session.ExternalProblems().Select(p => p.Code + p.PartId)));

    /// <summary>The session changed: a new revision when the design did (an edit, Undo, Redo, a reload), and one Changed when anything the handle shows did.</summary>
    private void OnSessionChanged()
    {
        var now = Snapshot();
        if (now == _seen) return;
        if (!ReferenceEquals(now.Views, _seen.Views)) _revision++;
        _seen = now;
        Changed?.Invoke();
    }

    public IReadOnlyList<ShellProblem> Problems(string? selection = null)
    {
        var views = _session.Views;
        var shown = _session.Current;
        var result = new List<ShellProblem>();
        foreach (var problem in _session.Problems)
        {
            var part = ProblemTargets.Of(problem, views, _session.Document)?.Id;
            if (selection is not null && (part is null || shown is null || !Inside(shown, part, selection))) continue;
            result.Add(Map(problem, part));
        }
        return result;
    }

    private static ShellProblem Map(DesignProblem problem, string? part) => new(
        problem.Code,
        problem.Message,
        problem.Severity == ProblemSeverity.Warning ? StudioProblemSeverity.Warning : StudioProblemSeverity.Problem,
        part,
        string.IsNullOrEmpty(problem.Path) ? null : problem.Path,
        problem.Refused ? "content" : problem.Design?.AdditionalProperties.TryGetValue("source", out var source) == true && source?.ToString() is { Length: > 0 } named ? named : "check");

    /// <summary>Whether <paramref name="part"/> is <paramref name="selection"/> or in it (a region's regions and parts, at any depth).</summary>
    private static bool Inside(DView view, string part, string selection)
    {
        if (part == selection) return true;
        if (!DesignEditor.IsRegion(selection)) return false;
        var region = DesignEditor.RegionId(selection);
        var depth = 0;
        for (var parent = DesignEditor.ParentOf(view, part); parent is not null && depth++ < 16;
             parent = DesignEditor.ParentOf(view, DesignEditor.RegionPrefix + parent))
            if (parent == region) return true;
        return false;
    }

    public Task<StudioLayoutResult> ApplyLayoutAsync(string view, IReadOnlyList<StudioLayoutOp> ops, StudioLayoutOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested) return Task.FromCanceled<StudioLayoutResult>(cancellationToken);
        return Task.FromResult(Apply(view, ops ?? [], options));
    }

    private StudioLayoutResult Apply(string view, IReadOnlyList<StudioLayoutOp> ops, StudioLayoutOptions? options)
    {
        if (_session.Views is not { } views || _session.Busy)
            return Refused(StudioLayoutRefusals.Busy, L["The studio is saving or reading the post: try again in a moment."]);
        if (_session.Locked)
            return Refused(StudioLayoutRefusals.Forbidden, L["The design is read only now: you may not change it."]);
        if (options?.BaseRevision is { } seen && seen != _revision)
            return Refused(StudioLayoutRefusals.Stale, L["The design changed since this was suggested: look at it again."]);
        if (StudioView(view) is not { } studioView || !_session.OfferedViews.Contains(studioView))
            return Refused(StudioLayoutRefusals.Unsupported, L["The studio has no {0} view here.", view]);
        if (ops.FirstOrDefault(o => !LayoutOps.Known.Contains(o.Kind)) is { } unknown)
            return Refused(StudioLayoutRefusals.Unsupported, L["The studio cannot do “{0}” to a design.", unknown.Kind]);

        DViews next;
        try
        {
            next = ops.Aggregate(views, (current, op) => LayoutOps.Apply(current, studioView, op, _session.HoldsBlockPermission));
        }
        catch (EditForbiddenException e)
        {
            return Refused(StudioLayoutRefusals.Forbidden, e.Message);
        }
        catch (EditException e)
        {
            return Refused(StudioLayoutRefusals.Invalid, e.Message);
        }
        if (ReferenceEquals(next, views)) return StudioLayoutResult.Done(_revision);
        if (!_session.Edit(_ => next))
            return Refused(StudioLayoutRefusals.Forbidden, L["The design is read only now: you may not change it."]);

        var label = options?.Label is { Length: > 0 } given ? given : L["Layout changed"];
        _session.Announce(options?.Source is { Length: > 0 } source
            ? L["{0} (by {1}). Undo takes it back.", label, source]
            : L["{0}. Undo takes it back.", label]);
        return StudioLayoutResult.Done(_revision);
    }

    private StudioLayoutResult Refused(string code, string reason) => StudioLayoutResult.Refused(code, reason, _revision);

    public bool Select(string? partId)
    {
        if (partId is not null && (_session.Current is not { } shown || !DesignEditor.Exists(shown, partId))) return false;
        _session.Select(partId);
        return true;
    }

    public Task CheckAsync(CancellationToken cancellationToken = default) => _session.CheckAsync();

    // ───────────── the design as a module's panel reads it (IStudioDesignView) ─────────────

    public bool Linked => _session.IsLinked(_session.View);

    public string? LinkedTo => _session.IsLinked(_session.View) && _session.BaseOf(_session.View) is { } baseView ? ViewKey(baseView) : null;

    /// <summary>
    /// A block permission the server lists for this post (<c>ads.place</c>), or the studio's own right to fork a view
    /// (<c>contentdesigner.views</c>), which the pane asks for to offer "make this view independent".
    /// </summary>
    public bool HoldsPermission(string permission) =>
        permission == "contentdesigner.views" ? _session.CanViews : _session.HoldsBlockPermission(permission);

    /// <summary>The blocks of a template in the view shown (a Linked view shows its base's), in region order.</summary>
    public IReadOnlyList<StudioBlock> Blocks(string template)
    {
        if (_session.Current is not { } design) return [];
        var blocks = new List<StudioBlock>();
        foreach (var region in design.AllRegions)
        {
            var children = DesignEditor.Children(design, region.Id);
            for (var index = 0; index < children.Count; index++)
                if (DesignEditor.FindPlacement(design, children[index]) is { Block: { } block } placement
                    && string.Equals(block.Template, template, StringComparison.Ordinal))
                    blocks.Add(new StudioBlock(placement.Part, region.Id, index, block.Data, placement.Hidden));
        }
        return blocks;
    }

    public IReadOnlyList<string> Regions => _session.Current is { } design ? [.. design.AllRegions.Select(r => r.Id)] : [];

    public string? SelectedRegion => _session.Current is { } design && _session.Selected is { } selected
        ? (DesignEditor.IsRegion(selected) ? DesignEditor.RegionId(selected) : DesignEditor.ParentOf(design, selected))
        : null;

    public Task<bool> ForkAsync(CancellationToken cancellationToken = default) => _session.ForkViewAsync(_session.View);

    /// <summary>The session closed: it stops listening, and lets go of every listener (so no module is kept loaded by it).</summary>
    public void Dispose()
    {
        _session.Changed -= OnSessionChanged;
        Changed = null;
        Committed = null;
    }
}

/// <summary>The contract's layout operations as the studio's own edits of one view (all through <see cref="DesignEditor"/>).</summary>
public static class LayoutOps
{
    /// <summary>The operation kinds the studio does (all of the contract's).</summary>
    public static IReadOnlySet<string> Known { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        StudioLayoutOps.Move, StudioLayoutOps.Hide, StudioLayoutOps.Show, StudioLayoutOps.Span, StudioLayoutOps.Token, StudioLayoutOps.Insert,
        StudioLayoutOps.Remove, StudioLayoutOps.SetData
    };

    /// <summary>One operation on <paramref name="view"/> (a studio view: "Mobile"); a refused one throws <see cref="EditException"/>.</summary>
    /// <param name="holds">
    /// Whether the caller holds a permission a block template asks for (null: all of them). A block of such a template cannot
    /// be inserted, changed, moved, hidden or removed without it, nor a region that holds one: the refusal is
    /// <see cref="EditForbiddenException"/>. The server checks every save again.
    /// </param>
    public static DViews Apply(DViews views, string view, StudioLayoutOp op, Func<string, bool>? holds = null)
    {
        if (op.Kind == StudioLayoutOps.Insert) return Insert(views, view, op, holds);
        if (op.Kind == StudioLayoutOps.SetData) return SetData(views, view, op, holds);
        var target = op.Target is { Length: > 0 } t ? t : throw new EditException(L["“{0}” needs a part.", op.Kind]);
        var shown = DesignEditor.Resolve(views, view);
        // A content that shows through the body has no placement of its own: hiding it is the one thing it can take.
        var throughBody = op.Kind == StudioLayoutOps.Hide && DesignEditor.IsContent(target);
        if (!DesignEditor.Exists(shown, target) && !throughBody)
            throw new EditException(L["The {0} view has no '{1}'.", Views.Label(view), target]);
        RequirePermissions(shown, target, op.Kind, holds);
        return op.Kind switch
        {
            StudioLayoutOps.Move => DesignEditor.MoveTo(views, view, target, Container(op.Parent), op.Index ?? int.MaxValue),
            StudioLayoutOps.Hide => DesignEditor.IsRegion(target) ? DesignEditor.SetHidden(views, view, target, true) : DesignEditor.Hide(views, view, target),
            StudioLayoutOps.Show => DesignEditor.SetHidden(views, view, target, false),
            StudioLayoutOps.Span => DesignEditor.SetSpan(views, view, target, Span(op.Value)),
            StudioLayoutOps.Token => Token(views, view, target, op.Value),
            StudioLayoutOps.Remove => DesignEditor.IsRegion(target)
                ? DesignEditor.RemoveRegion(views, view, DesignEditor.RegionId(target))
                : DesignEditor.Unplace(views, view, target),
            _ => throw new EditException(L["The studio cannot do “{0}” to a design.", op.Kind])
        };
    }

    /// <summary>
    /// Inserts a block part, <c>{ "template": "related-links", "data": { ... } }</c>, into a region (<see cref="StudioLayoutOp.Parent"/>,
    /// as "region:main" or "main") at <see cref="StudioLayoutOp.Index"/> (null: the end). The template must be in the catalog and its data
    /// must fit it (<see cref="BlockCatalog.Check"/>); what is kept is the checked data, never the raw value.
    /// </summary>
    private static DViews Insert(DViews views, string view, StudioLayoutOp op, Func<string, bool>? holds)
    {
        if (Container(op.Parent) is not { Length: > 0 } region) throw new EditException(L["“insert” needs a region to put the part in."]);
        if (op.Index is < 0) throw new EditException(L["The position of an insert is 0 or more (or none: the end)."]);
        if (op.Value is not { ValueKind: JsonValueKind.Object } part
            || !part.TryGetProperty("template", out var template) || template.ValueKind != JsonValueKind.String
            || !part.TryGetProperty("data", out var data))
            throw new EditException(L["A part to insert is { \"template\": ..., \"data\": ... }."]);
        if (BlockCatalog.Check(template.GetString(), data, out var reason) is not { } kept) throw new EditException(reason);
        Require(BlockCatalog.RequiredPermission(template.GetString()), holds);
        return DesignEditor.InsertBlock(views, view, new DBlock(template.GetString()!, kept), region, op.Index ?? int.MaxValue).Views;
    }

    /// <summary>
    /// Sets the data of a block part (<see cref="StudioLayoutOp.Target"/>) to <see cref="StudioLayoutOp.Value"/>, checked like an
    /// insert: the template's own check, then the permission the template asks for. The part keeps its id and its place.
    /// </summary>
    private static DViews SetData(DViews views, string view, StudioLayoutOp op, Func<string, bool>? holds)
    {
        if (op.Target is not { Length: > 0 } target || !DesignEditor.IsBlock(target)) throw new EditException(L["“{0}” needs a block part.", op.Kind]);
        var shown = DesignEditor.Resolve(views, view);
        if (DesignEditor.FindPlacement(shown, target)?.Block is not { } block)
            throw new EditException(L["The {0} view has no '{1}'.", Views.Label(view), target]);
        if (op.Value is not { ValueKind: JsonValueKind.Object } data) throw new EditException(L["The data of a block is a JSON object."]);
        Require(BlockCatalog.RequiredPermission(block.Template), holds);
        if (BlockCatalog.Check(block.Template, data, out var reason) is not { } kept) throw new EditException(reason);
        return DesignEditor.SetBlockData(views, view, target, kept);
    }

    /// <summary>
    /// A block whose template asks for a permission (or, for a removal, a region that holds one) is the caller's to touch only
    /// with it. A region's other edits (moving it, hiding it) leave its blocks as they are.
    /// </summary>
    private static void RequirePermissions(DView shown, string target, string kind, Func<string, bool>? holds)
    {
        if (holds is null) return;
        if (DesignEditor.IsRegion(target))
        {
            if (kind == StudioLayoutOps.Remove)
                foreach (var part in Inside(shown, DesignEditor.RegionId(target)))
                    Require(DesignEditor.FindPlacement(shown, part)?.Block is { } block ? BlockCatalog.RequiredPermission(block.Template) : null, holds);
            return;
        }
        if (DesignEditor.FindPlacement(shown, target)?.Block is { } own) Require(BlockCatalog.RequiredPermission(own.Template), holds);
    }

    /// <summary>The parts in a region and in the regions inside it, at any depth.</summary>
    private static IEnumerable<string> Inside(DView view, string regionId)
    {
        foreach (var child in DesignEditor.Children(view, regionId))
        {
            if (DesignEditor.IsRegion(child)) foreach (var part in Inside(view, DesignEditor.RegionId(child))) yield return part;
            else yield return child;
        }
    }

    private static void Require(string? permission, Func<string, bool>? holds)
    {
        if (permission is null || holds is null || holds(permission)) return;
        throw new EditForbiddenException(BlockGuard.Reason(permission));
    }

    /// <summary>A container as a part id ("region:main") or a region id ("main"); null is the top (regions only).</summary>
    private static string? Container(string? parent) =>
        parent is null ? null : DesignEditor.IsRegion(parent) ? DesignEditor.RegionId(parent) : parent;

    /// <summary>A span: a whole number of grid columns (1–12), or "full".</summary>
    private static string Span(JsonElement? value)
    {
        var span = value switch
        {
            { ValueKind: JsonValueKind.Number } v when v.TryGetInt32(out var n) => n.ToString(CultureInfo.InvariantCulture),
            { ValueKind: JsonValueKind.String } v => v.GetString(),
            _ => null
        };
        return span is not null && Tokens.Spans.Contains(span) ? span : throw new EditException(L["A span is a number of columns from 1 to 12, or full."]);
    }

    /// <summary>A token: <c>{ "property": "width", "token": "wide" }</c>; a value the theme does not pin is refused (never a raw value).</summary>
    private static DViews Token(DViews views, string view, string target, JsonElement? value)
    {
        string? Read(string name) =>
            value is { ValueKind: JsonValueKind.Object } v && v.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
        var property = Read("property");
        var token = Read("token");
        if (property is null || token is null || !Tokens.IsKnown(property, token))
            throw new EditException(L["'{0}' is not a value of the token '{1}'.", token ?? "", property ?? ""]);
        return DesignEditor.SetToken(views, view, target, property, token);
    }
}
