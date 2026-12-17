using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;
using RenderDocument = soft.square.net.ContentDesigner.Rendering.Model.RenderDocument;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// One open post in the studio: what the page and every panel share (the panels are separate Blazor root components,
/// mounted by the host's mb-module-panel, so they find the session through <see cref="StudioSessions"/>). It holds the
/// workspace, the unsaved views with undo, the current view and selection, the last check and the change feed, and
/// raises <see cref="Changed"/> after every change. Calls to the API go through <see cref="RunAsync"/>.
/// </summary>
public sealed partial class StudioSession
{
    private const int UndoDepth = 50;
    private const int ActivityKept = 100;

    private readonly Func<ContentDesignerClient> _api;
    private readonly Func<Exception, string> _describe;
    private readonly Func<string, string, ValueTask> _toast;
    private readonly Stack<DViews> _undo = new();
    private readonly Stack<DViews> _redo = new();
    private readonly IDraftStore? _drafts;
    private readonly string _owner;
    private int _busy;

    /// <param name="drafts">Where unsaved work is kept while it may not be saved (null: only while the page is open).</param>
    /// <param name="owner">Who is signed in, so people sharing a browser keep their own copies.</param>
    public StudioSession(int postId, Func<ContentDesignerClient> api, Func<Exception, string> describe, Func<string, string, ValueTask> toast,
        IDraftStore? drafts = null, string? owner = null)
    {
        _drafts = drafts;
        _owner = string.IsNullOrWhiteSpace(owner) ? "anonymous" : owner;
        PostId = postId;
        _api = api;
        _describe = describe;
        _toast = toast;
    }

    public int PostId { get; }

    public WorkspaceDto? Workspace { get; private set; }

    /// <summary>What Content holds: the studio edits it and compares a save with it.</summary>
    public RenderDocument? Document { get; private set; }

    /// <summary>
    /// The post as readers get it: its fields' value rules applied (the workspace's <c>ShownDocument</c>), so a value a rule
    /// hides is not drawn and a calculated one is the computed one, whatever was stored. What the canvas and the tiles draw;
    /// <see cref="Document"/> is what is edited. The same document when no rule changes anything.
    /// </summary>
    public RenderDocument? Shown => _shown is not null && ReferenceEquals(_shownOf, Document) ? _shown : Document;

    private RenderDocument? _shown;
    private RenderDocument? _shownOf;

    /// <summary>Takes <paramref name="document"/>, and <paramref name="shown"/> as the one drawn for it (null: it is drawn as it is).</summary>
    private void Take(RenderDocument document, RenderDocument? shown)
    {
        Document = document;
        _shown = shown;
        _shownOf = document;
    }

    public PostDesignDto? Design { get; private set; }
    public IReadOnlyDictionary<int, RenderBlockTemplate> BlockTemplates { get; private set; } = new Dictionary<int, RenderBlockTemplate>();

    /// <summary>The tenant's block templates (the Explorer, the Toolbox and Properties list them).</summary>
    public IReadOnlyList<BlockTemplateDto> BlockTemplateList { get; private set; } = [];
    public IReadOnlyList<DocumentTemplateDto> Templates { get; private set; } = [];

    /// <summary>The views as edited; <see cref="Saved"/> as last read or saved.</summary>
    public DViews? Views { get; private set; }
    public DViews? Saved { get; private set; }
    public bool Dirty => Views is not null && !ReferenceEquals(Views, Saved);

    public string View { get; private set; } = Studio.Views.Mobile;

    /// <summary>
    /// Whether the studio offers the AMP view: the tenant's AMP setting in Module.Seo (<see cref="ReadAmpAsync"/>). True
    /// until it says otherwise, and when it can't say (not installed, unreachable). Off, the AMP view, its preview, its
    /// checks and anything that writes to it are not offered; the AMP view as stored is kept and saved as it is.
    /// </summary>
    public bool AmpOffered { get; private set; } = true;

    /// <summary>The views the studio offers: all four, or the three web ones while the tenant's AMP is off.</summary>
    public IReadOnlyList<string> OfferedViews => AmpOffered ? Studio.Views.All : Studio.Views.Web;

    /// <summary>The views a whole-design action (apply a template, check) names: null for all, the web ones while AMP is off.</summary>
    private List<ViewKind?>? OfferedKinds => AmpOffered ? null : [.. Studio.Views.Web.Select(v => (ViewKind?)Studio.Views.Kind(v))];

    /// <summary>Asks Module.Seo whether the tenant uses AMP; without an answer the AMP view stays offered.</summary>
    public async Task ReadAmpAsync(ITenantAmp? amp, CancellationToken ct = default)
    {
        var offered = amp is null || await amp.AmpAsync(ct) != false;
        if (offered == AmpOffered) return;
        AmpOffered = offered;
        if (!offered && View == Studio.Views.Amp) View = Studio.Views.Mobile;
        Notify();
    }
    public string? Selected { get; private set; }
    public string? Culture { get; private set; }
    public string? Direction { get; private set; }
    public bool ShowHidden { get; private set; } = true;

    /// <summary>Whether the library picker ("add existing content") is open.</summary>
    public bool LibraryOpen { get; private set; }

    public void ShowLibrary(bool open)
    {
        if (open && Locked) return;
        if (LibraryOpen == open) return;
        LibraryOpen = open;
        Notify();
    }

    public DesignReport? Report { get; private set; }
    public bool Checking { get; private set; }

    /// <summary>
    /// True when the views or the culture changed since <see cref="Report"/> was made: the report is shown as out of
    /// date until the next Check (an undo back to the checked views makes it current again).
    /// </summary>
    public bool ReportStale => Report is not null && (!ReferenceEquals(_checkedViews, Views) || _checkedCulture != Culture);

    private DViews? _checkedViews;
    private string? _checkedCulture;

    /// <summary>The post's change feed, newest first, and the last event id read.</summary>
    public List<FeedEvent> Activity { get; } = [];
    public long LastEvent { get; private set; }

    /// <summary>What Content refused the post or its contents with, and has not accepted since.</summary>
    public ContentRefusals Refusals { get; } = new();

    /// <summary>
    /// The Problems panel: the last check's findings (a content checked while typing shows that check instead) with
    /// Content's refusals joined in.
    /// </summary>
    public IReadOnlyList<StudioProblem> Problems => ExternalProblems is null
        ? ContentRefusals.Merge(DesignFindings(), Refusals.All, Document)
        : [.. ContentRefusals.Merge(DesignFindings(), Refusals.All, Document), .. ExternalFindings()];

    /// <summary>
    /// Other modules' findings about the open design (<see cref="IStudioProblemSources"/>, A2-4): the page gives the asker, so the
    /// Problems pane, the canvas marks, the Writer's checklist and the handle's problems all see them with the studio's own.
    /// </summary>
    public Func<IReadOnlyList<ModularBlazor.Abstractions.Shell.StudioProblem>>? ExternalProblems { get; set; }

    /// <summary>The external findings as rows of the Problems panel, each pointing at its block in the view shown (a part the view lacks points nowhere).</summary>
    private IEnumerable<StudioProblem> ExternalFindings()
    {
        var shown = Current;
        foreach (var found in ExternalProblems!())
        {
            var index = found.PartId is { } part && shown is not null ? IndexOfPlacement(shown, part) : -1;
            var design = new DesignProblem
            {
                View = index < 0 ? null : new View { Value = Studio.Views.Kind(View) },
                Severity = found.Severity == ModularBlazor.Abstractions.Shell.StudioProblemSeverity.Warning ? ProblemSeverity.Warning : ProblemSeverity.Error,
                Code = found.Code,
                Path = index < 0 ? found.Path ?? "" : $"/{View.ToLowerInvariant()}/placements/{index}",
                Message = found.Message
            };
            design.AdditionalProperties["source"] = found.Source;
            yield return new StudioProblem(design, null, null, found.Message);
        }
    }

    private static int IndexOfPlacement(DView design, string part)
    {
        for (var i = 0; i < design.AllPlacements.Count; i++)
            if (design.AllPlacements[i].Part == part) return i;
        return -1;
    }

    /// <summary>The problems about one part (a selection id), in any view.</summary>
    public IReadOnlyList<StudioProblem> ProblemsOf(string id) => [.. Problems.Where(p => ProblemTargets.IsAbout(p, id, Views, Document))];

    /// <summary>Raised when a part with problems is selected: the studio brings the Problems panel forward.</summary>
    public event Action? ProblemsWanted;

    private string? NodeOf(string contentId) => Workspace?.Contents.FirstOrDefault(c => c.ContentId == contentId)?.NodeId;

    /// <summary>Content ids that changed in the last reload, for the canvas and the tray to flash.</summary>
    public IReadOnlySet<string> ChangedContents { get; private set; } = new HashSet<string>();

    public bool Busy => _busy > 0;
    public string? Error { get; private set; }

    /// <summary>Why the post could not be opened (404, 403, else); <see cref="StudioOpenFailure.None"/> once it is open.</summary>
    public StudioOpenFailure OpenFailure { get; private set; }
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>The current view's design as it shows (its own, or the one it inherits).</summary>
    public DView? Current => Views is null ? null : DesignEditor.Resolve(Views, View);

    public string? InheritsFrom => Views?[View].LinkedTo;

    public event Action? Changed;

    public void Notify() => Changed?.Invoke();

    /// <summary>
    /// Raised after a save that changes the post's page: the design (saved, or a document template applied), a content's
    /// values, a text edited in place, a publish.
    /// The SEO panel checks then (never while the editor types).
    /// </summary>
    public event Action? PageSaved;

    /// <summary>Something was saved: the page's listeners (the SEO panel) and other modules (<see cref="Commit"/>) are told.</summary>
    internal void RaiseSaved(string target = ModularBlazor.Abstractions.Shell.StudioCommitTargets.Design, string? partId = null)
    {
        PageSaved?.Invoke();
        Commit(ModularBlazor.Abstractions.Shell.StudioCommitKinds.Saved, target, partId: partId);
    }

    /// <summary>A content value to focus in Properties once it shows (a finding's "go to"); taken by the form that shows it.</summary>
    public (string ContentId, string Property)? FocusValue { get; private set; }

    /// <summary>Selects a part and asks Properties to focus one of a content's values.</summary>
    public void GoTo(string? select, string? contentId, string? property)
    {
        FocusValue = contentId is not null && property is not null ? (contentId, property) : null;
        if (select is not null && select != Selected) Select(select);
        else Notify();
    }

    /// <summary>The value to focus for a content, cleared once taken.</summary>
    public string? TakeFocusValue(string contentId)
    {
        if (FocusValue is not { } focus || focus.ContentId != contentId) return null;
        FocusValue = null;
        return focus.Property;
    }

    // ───────────── loading ─────────────

    /// <summary>
    /// Opens the post: its workspace, a design (made from the kind's default when it has none, and the caller may arrange
    /// the post), the templates, the feed (for what Content refused) and any work kept from an earlier visit.
    /// </summary>
    public async Task<bool> OpenAsync()
    {
        var opened = await RunAsync(LoadAsync);
        // Only the first read decides it: a post whose workspace never arrived is "not opened", whatever failed after.
        OpenFailure = opened ? StudioOpenFailure.None : Workspace is not null ? StudioOpenFailure.None : _lastStatus switch
        {
            404 => StudioOpenFailure.NotFound,
            403 => StudioOpenFailure.Forbidden,
            _ => StudioOpenFailure.Other
        };
        if (opened) await RestoreKeptAsync();
        return opened;
    }

    private async Task LoadAsync(ContentDesignerClient api)
    {
        var workspace = await api.GetWorkspaceAsync(PostId, Culture);
        Accept(workspace);
        if (workspace.Rights is { } rights) await ApplyRightsAsync(rights);
        var design = workspace.Design ?? (Locked ? null : await api.OpenDesignAsync(PostId, new OpenRequest()));
        if (design is not null) TakeDesign(design, clearHistory: true);

        await LoadBlockTemplatesAsync(api);
        Templates = await api.ListDocumentTemplatesAsync(workspace.Post.Kind);

        // The whole feed: the activity shows its end, and the refusals it still holds open are Problems.
        var page = await api.GetPostEventsAsync(PostId, 0);
        var events = page.Events.ToList();
        while (page.More)
        {
            page = await api.GetPostEventsAsync(PostId, page.Last);
            events.AddRange(page.Events);
        }
        LastEvent = page.Last;
        Refusals.Clear();
        foreach (var e in events) Refusals.Apply(e, NodeOf);
        Activity.Clear();
        Activity.AddRange(events.AsEnumerable().Reverse().Take(20));
    }

    private async Task LoadBlockTemplatesAsync(ContentDesignerClient api)
    {
        // A template migrated to a display (Displays D2) is gone from the studio: its placements name the display.
        var templates = (await api.ListBlockTemplatesAsync()).Where(t => t.MigratedTo is null).ToList();
        BlockTemplateList = [.. templates.OrderBy(t => t.FieldKey, StringComparer.Ordinal).ThenBy(t => t.View).ThenBy(t => t.Name, StringComparer.CurrentCulture)];
        BlockTemplates = templates.ToDictionary(t => t.Id, t => new RenderBlockTemplate(t.PartOrder, t.HiddenParts,
            t.Tokens is null ? null : new Dictionary<string, string>(t.Tokens)));
    }

    /// <summary>The post again (after a change in Content), keeping the design, the edits and the selection.</summary>
    public Task<bool> ReloadPostAsync(IReadOnlySet<string>? changed = null) => RunAsync(async api =>
    {
        var workspace = await api.GetWorkspaceAsync(PostId, Culture);
        Accept(workspace);
        ChangedContents = changed ?? new HashSet<string>();
        if (workspace.Rights is { } rights) await ApplyRightsAsync(rights);
    }, toast: false);

    private void Accept(WorkspaceDto workspace)
    {
        Workspace = workspace;
        Take(StudioJson.Convert<RenderDocument>(workspace.Document),
            workspace.ShownDocument is { } shown ? StudioJson.Convert<RenderDocument>(shown) : null);
        Direction ??= Document!.Direction;
        Culture ??= Document!.Culture;
    }

    internal void TakeDesign(PostDesignDto design, bool clearHistory)
    {
        if (Views is not null && !clearHistory) Push(Views);
        Design = design;
        Views = Saved = StudioJson.From(design.Draft);
        if (clearHistory) { _undo.Clear(); _redo.Clear(); }
        if (Selected is not null && Current is { } current && !DesignEditor.Exists(current, Selected)
            && !NestedBlocks.IsNested(Document, Selected)) Selected = null;
    }

    // ───────────── editing ─────────────

    /// <summary>Applies an edit to the views (undoable); a refused edit shows its reason and changes nothing.</summary>
    public bool Edit(Func<DViews, DViews> edit, string? select = null)
    {
        if (Views is null) return false;
        if (Locked)
        {
            _ = _toast(L["The design is read only now: you may not change it."], "warning");
            return false;
        }
        DViews next;
        try { next = edit(Views); }
        catch (EditException e)
        {
            _ = _toast(e.Message, "warning");
            return false;
        }
        if (ReferenceEquals(next, Views)) return false;
        // The block rights the server checks on save (ads.place): refused here, whichever pane made the edit.
        if (Rights?.BlockPermissions is not null && BlockGuard.Refusal(Views, next, HoldsBlockPermission) is { } refusal)
        {
            _ = _toast(refusal, "warning");
            return false;
        }
        if (PlacesNested(Views, next))
        {
            // Delete, drop, a template or a display on it would give it a place of its own, which nothing renders.
            _ = _toast(L["A block inside another is laid out with it: it has no place or style of its own on the page."], "warning");
            return false;
        }
        Push(Views);
        _redo.Clear();
        Views = next;
        if (select is not null) Selected = select;
        Notify();
        return true;
    }

    /// <summary>Whether an edit adds a placement of a content that sits inside another one.</summary>
    private bool PlacesNested(DViews before, DViews after) =>
        Studio.Views.All.Any(view => DesignEditor.Resolve(after, view).AllPlacements.Any(p =>
            NestedBlocks.IsNested(Document, p.Part) && DesignEditor.FindPlacement(DesignEditor.Resolve(before, view), p.Part) is null));

    /// <summary><see cref="Edit"/> for an edit that also says what to select (a region it added).</summary>
    public bool EditWith(Func<DViews, (DViews Views, string? Select)> edit)
    {
        string? select = null;
        if (!Edit(v =>
            {
                var (next, selected) = edit(v);
                select = selected;
                return next;
            })) return false;
        if (select is not null && Selected != select)
        {
            Selected = select;
            Notify();
        }
        return true;
    }

    private void Push(DViews views)
    {
        _undo.Push(views);
        if (_undo.Count > UndoDepth)
        {
            var keep = _undo.Take(UndoDepth).Reverse().ToList();
            _undo.Clear();
            foreach (var v in keep) _undo.Push(v);
        }
    }

    public void Undo()
    {
        if (Locked || Views is null || _undo.Count == 0) return;
        _redo.Push(Views);
        Views = _undo.Pop();
        Notify();
    }

    public void Redo()
    {
        if (Locked || Views is null || _redo.Count == 0) return;
        _undo.Push(Views);
        Views = _redo.Pop();
        Notify();
    }

    /// <summary>Drops the unsaved edits.</summary>
    public void Revert()
    {
        if (Locked || !Dirty || Saved is null) return;
        Push(Views!);
        Views = Saved;
        Notify();
    }

    public void SelectView(string view)
    {
        if (View == view || (!AmpOffered && view == Studio.Views.Amp)) return;
        View = view;
        Notify();
    }

    public void Select(string? id)
    {
        if (Selected == id) return;
        Selected = id;
        Notify();
        if (id is not null && ProblemsOf(id).Count > 0) ProblemsWanted?.Invoke();
    }

    public void SetShowHidden(bool show)
    {
        ShowHidden = show;
        Notify();
    }

    public void SetDirection(string? direction)
    {
        Direction = direction;
        Notify();
    }

    /// <summary>
    /// The language the post opens in: the user's UI language, so an Arabic UI reads the post in Arabic, right to left.
    /// Only before the post is read (<see cref="OpenAsync"/>); without it the server falls back to English. The culture
    /// box changes it afterwards.
    /// </summary>
    public void StartIn(string? culture)
    {
        if (Workspace is null && Culture is null && !string.IsNullOrWhiteSpace(culture)) Culture = culture.Trim();
    }

    /// <summary>Reads the post in another language (its translation overlay, when Content serves one).</summary>
    public async Task SetCultureAsync(string? culture)
    {
        Culture = string.IsNullOrWhiteSpace(culture) ? null : culture.Trim();
        Direction = null;
        await ReloadPostAsync();
        Direction ??= Document?.Direction;
        Notify();
    }

    // ───────────── drag and drop ─────────────

    /// <summary>The block field of a content of the post.</summary>
    public string? FieldOf(string contentId) => Workspace?.Contents.FirstOrDefault(c => c.ContentId == contentId)?.FieldKey;

    public BlockTemplateDto? BlockTemplate(int id) => BlockTemplateList.FirstOrDefault(t => t.Id == id);

    /// <summary>A drop on the canvas: one edit (undoable), or a library content added to the post and then placed.</summary>
    public async Task<bool> DropAsync(CanvasDrop drop)
    {
        if (Views is null || Locked) return false;
        if (drop.Key is not null && StructureRefused()) return false; // an item from the palette adds a region or block
        DropPlan plan;
        // Dropped next to a block inside another: next to the content that holds it.
        if (drop.TargetId is { } over && Palette.Parse(drop.Key)?.Kind != PaletteKind.Template && NestedBlocks.IsNested(Document, over))
            drop = drop with { TargetId = NestedBlocks.TopPart(Document, over) };
        try
        {
            plan = DropPlanner.Plan(Views, View, drop, FieldOf, id => BlockTemplate(id) is { } t
                ? new TemplateInfo(t.Id, t.FieldKey, t.View?.ToString() ?? "", t.Tokens is null ? null : new Dictionary<string, string>(t.Tokens))
                : null);
        }
        catch (EditException e)
        {
            await _toast(e.Message, "warning");
            return false;
        }
        if (plan.Attach is { } attach) return await AttachAsync(attach.ContentId, required: false, attach.RegionId, attach.Index);
        return plan.Edit is { } edit && EditWith(edit);
    }

    // ───────────── the library ─────────────

    public async Task<LibraryPage?> LibraryAsync(string? fieldKey, string? stage, Guid? unitId, int skip, int take)
    {
        LibraryPage? page = null;
        await RunAsync(async api => page = await api.ListLibraryAsync(fieldKey, stage, null, skip, take, unitId), toast: false);
        return page;
    }

    /// <summary>The units to filter the library by; empty when Organization does not name any.</summary>
    public async Task<IReadOnlyList<UnitName>> UnitsAsync()
    {
        IReadOnlyList<UnitName> units = [];
        await RunAsync(async api => units = [.. await api.ListUnitsAsync()], toast: false);
        return units;
    }

    public async Task<LibraryItemDto?> LibraryItemAsync(string contentId)
    {
        LibraryItemDto? item = null;
        await RunAsync(async api => item = await api.GetLibraryItemAsync(contentId), toast: false);
        return item;
    }

    /// <summary>
    /// Adds a library content to the post (at the post's version), then places it in a region at a position when one is
    /// given (otherwise it shows through the <c>body</c>). A post that changed meanwhile is reloaded, and nothing is added.
    /// </summary>
    public Task<bool> AttachAsync(string contentId, bool required, string? regionId = null, int index = int.MaxValue) => RunAsync(async api =>
    {
        if (Workspace is null) return;
        if (Locked) throw new InvalidOperationException(L["You may not change this post now."]);
        if (Workspace.Contents.Any(c => c.ContentId == contentId))
        {
            await _toast(L["That content is in the post already."], "info");
            return;
        }
        try
        {
            Accept(await api.AttachContentAsync(PostId, new AttachRequest
            {
                PostVersion = Workspace.Post.Version, ContentId = contentId, Required = required, Culture = Culture
            }));
        }
        catch (ContentDesignerApiException e) when (e.StatusCode == 409)
        {
            Accept(await api.GetWorkspaceAsync(PostId, Culture));
            throw new InvalidOperationException(L["The post changed in Content meanwhile; it is reloaded. Add the content again."]);
        }
        ChangedContents = new HashSet<string> { contentId };
        var part = "content:" + contentId;
        if (regionId is not null) Edit(v => DesignEditor.PlaceAt(v, View, part, regionId, index), part);
        else Select(part);
        await _toast(L["The content is added to the post."], "success");
    });

    /// <summary>
    /// Removes a content from the post (it stays in the library), at the post's version, and takes it out of the four
    /// views. A post that changed meanwhile is reloaded, and nothing is removed.
    /// </summary>
    public Task<bool> DetachAsync(string contentId) => RunAsync(async api =>
    {
        if (Workspace is null) return;
        if (Locked) throw new InvalidOperationException(L["You may not change this post now."]);
        try
        {
            Accept(await api.DetachContentAsync(PostId, contentId, Workspace.Post.Version, Culture));
        }
        catch (ContentDesignerApiException e) when (e.StatusCode == 409)
        {
            Accept(await api.GetWorkspaceAsync(PostId, Culture));
            throw new InvalidOperationException(L["The post changed in Content meanwhile; it is reloaded. Remove the content again."]);
        }
        var part = "content:" + contentId;
        Edit(v => DesignEditor.Forget(v, part));
        if (Selected == part) Select(null);
        await _toast(L["The content is removed from the post. It stays in the library."], "success");
    });

    /// <summary>
    /// Saves a content's values (its whole values object) through Content as one revision. <paramref name="before"/> is
    /// what the form started from: values changed meanwhile reload the post and nothing is saved. A 422 lists Content's
    /// refusals in Problems. <paramref name="style"/>: the node's style from DynamicFields' editor (null keeps it), and
    /// <paramref name="styleBefore"/> the style that editor started from: a style the field has that was changed meanwhile
    /// counts as changed values do. True when saved.
    /// </summary>
    public Task<bool> EditContentValuesAsync(string contentId, System.Text.Json.JsonElement values, System.Text.Json.JsonElement? before,
        System.Text.Json.JsonElement? style = null, System.Text.Json.JsonElement? styleBefore = null) =>
        SaveValuesAsync(contentId, values, before, style, styleBefore, null);

    /// <summary>
    /// <see cref="EditContentValuesAsync"/>. <paramref name="instead"/> gives other values and another style to send and the
    /// values to compare with, or null for none: it is asked before the save, and again when Content answers that the content
    /// changed. The style they are sent with is compared with <paramref name="styleBefore"/> every time.
    /// </summary>
    private Task<bool> SaveValuesAsync(string contentId, System.Text.Json.JsonElement values, System.Text.Json.JsonElement? before,
        System.Text.Json.JsonElement? style, System.Text.Json.JsonElement? styleBefore,
        Func<(System.Text.Json.JsonElement Values, System.Text.Json.JsonElement Before, System.Text.Json.JsonElement? Style)?>? instead) => RunAsync(async api =>
    {
        if (Workspace is null) return;
        if (instead?.Invoke() is { } other) (values, before, style) = other;
        await CheckValuesAsync(contentId, values, style, now: true); // E4: Problems and the canvas say it first
        try
        {
            Accept(await SendValuesAsync(api, contentId,
                new ContentValuesEdit { Values = values, Before = before, Culture = Culture, Style = style, StyleBefore = styleBefore }, instead));
            Refusals.Clear(contentId);
            CheckSaved(contentId, values);
            ChangedContents = new HashSet<string> { contentId };
        }
        catch (ContentDesignerApiException e)
        {
            switch (e.StatusCode)
            {
                case 422 when ContentRefusals.FromAnswer(AnswerOf(e), contentId) is { Count: > 0 } problems:
                    Refusals.Add(contentId, problems);
                    throw new InvalidOperationException(L["Content refused the values: see Problems."]);
                case 403:
                    // Refused for the formatting alone (a link without the full right, say): the other values stay editable.
                    if (ChangesRichText(contentId, values, before))
                    {
                        await VerifyRightsAsync();
                        if (RichTextOf(contentId) != "full") break;
                    }
                    RefuseValues(contentId); // read only for the rest of the visit, as text refused in place
                    break;
            }
            throw;
        }
        await _toast(L["The content is saved."], "success");
        RaiseSaved(ModularBlazor.Abstractions.Shell.StudioCommitTargets.Values, ContentPartPrefix + contentId);
    });

    /// <summary>
    /// Sends a values save. A 409 reads the post again, and nothing is saved, unless <paramref name="instead"/> then gives
    /// something else to compare with than what was just refused: that is sent instead.
    /// </summary>
    private async Task<WorkspaceDto> SendValuesAsync(ContentDesignerClient api, string contentId, ContentValuesEdit edit,
        Func<(System.Text.Json.JsonElement Values, System.Text.Json.JsonElement Before, System.Text.Json.JsonElement? Style)?>? instead)
    {
        while (true)
        {
            try
            {
                return await api.EditContentValuesAsync(PostId, contentId, edit);
            }
            catch (ContentDesignerApiException e) when (e.StatusCode == 409)
            {
                Accept(await api.GetWorkspaceAsync(PostId, Culture));
                if (instead?.Invoke() is not { } other || (edit.Before is { } sent && System.Text.Json.JsonElement.DeepEquals(other.Before, sent)))
                    throw new InvalidOperationException(L["Someone changed this content in Content meanwhile; it is reloaded. Edit it again."]);
                (edit.Values, edit.Before, edit.Style) = other;
            }
        }
    }

    // ───────────── block templates ─────────────

    /// <summary>
    /// Saves how a content shows as a block template of its field: in this view, or one template per view (named
    /// "{name} · {view}"), from the views as edited (unsaved ones too).
    /// </summary>
    public Task<bool> SaveBlockAsTemplateAsync(string part, string name, bool allViews, bool withContent) => RunAsync(async api =>
    {
        if (Views is null) return;
        var design = StudioJson.ToApi(Views);
        var views = allViews ? OfferedViews : [View];
        foreach (var view in views)
            await api.SaveBlockAsTemplateAsync(PostId, Studio.Views.Device(view), new SaveBlockRequest
            {
                Part = part, Name = allViews ? $"{name} · {Studio.Views.Label(view)}" : name, WithContent = withContent, Design = design
            });
        await LoadBlockTemplatesAsync(api);
        await _toast(allViews ? L["Saved as block templates: {0}.", views.Count] : L["Saved as the block template \"{0}\".", name], "success");
    });

    /// <summary>Renames a block template, or changes its inner parts (their order and the hidden ones).</summary>
    public Task<bool> EditBlockTemplateAsync(BlockTemplateDto template, string name, IReadOnlyList<string> partOrder, IReadOnlyList<string> hiddenParts) =>
        RunAsync(async api =>
        {
            await api.EditBlockTemplateAsync(template.Id, new BlockTemplateEdit
            {
                Version = template.Version, Name = name, PartOrder = partOrder, HiddenParts = hiddenParts, Tokens = template.Tokens, Content = template.Content
            });
            await LoadBlockTemplatesAsync(api);
        });

    public Task<bool> DeleteBlockTemplateAsync(BlockTemplateDto template) => RunAsync(async api =>
    {
        await api.DeleteBlockTemplateAsync(template.Id, template.Version);
        await LoadBlockTemplatesAsync(api);
        await _toast(L["The block template \"{0}\" is deleted.", template.Name], "success");
    });

    // ───────────── saving and the API ─────────────

    /// <summary>Saves the draft; while the design may not be changed, keeps the work and saves it when it may again.</summary>
    public async Task<bool> SaveAsync()
    {
        if (Locked)
        {
            if (Dirty)
            {
                SavePending = true;
                await KeepAsync();
                await _toast(L["Not saved yet: your work is kept and will be saved when your rights return."], "warning");
                Notify();
            }
            return false;
        }
        var saved = await RunAsync(async api =>
        {
            if (!Dirty || Design is null || Views is null) return;
            var edited = Views;
            Design = await api.SaveDesignAsync(PostId, new SaveRequest { Version = Design.Version, Views = StudioJson.ToApi(edited) });
            Views = Saved = edited; // keep the instance: the canvas and the undo stack refer to it
            SavePending = false;
            await DropKeptAsync();
            await _toast(L["Design saved."], "success");
            RaiseSaved();
        });
        if (!saved && Locked && Dirty)
        {
            SavePending = true; // the server refused this save: it is owed
            await KeepAsync();
            Notify();
        }
        return saved;
    }

    /// <summary>Saves first when there are unsaved edits (template and publish actions work on the stored draft).</summary>
    internal async Task<bool> SavedFirstAsync() => !Dirty || await SaveAsync();

    /// <summary>The checks (and the JSON-LD) of the views as edited, without saving them.</summary>
    public async Task<bool> CheckAsync()
    {
        if (Views is not { } views) return false;
        var culture = Culture;
        Checking = true;
        Notify();
        try
        {
            return await RunAsync(async api =>
            {
                var held = HeldNowByNode(); // before asking: the post may be read again, without a value or a style, while the answer is on its way
                Report = await api.CheckDesignAsync(PostId, new CheckRequest { Design = StudioJson.ToApi(views), Culture = culture, Views = OfferedKinds });
                _reportHeld = held;
                (_checkedViews, _checkedCulture) = (views, culture);
                ForgetSavedChecks();
            }, toast: false);
        }
        finally
        {
            Checking = false;
            Notify();
        }
    }

    public async Task<PreviewDto?> PreviewAsync(bool amp)
    {
        PreviewDto? result = null;
        if (Views is null || (amp && !AmpOffered)) return null;
        await RunAsync(async api => result = await api.PreviewDesignAsync(PostId,
            new PreviewRequest { Amp = amp, Culture = Culture, Views = StudioJson.ToApi(Views) }), toast: false);
        return result;
    }

    /// <summary>Takes a document template's views: all of them, or only the current view's.</summary>
    public Task<bool> ApplyTemplateAsync(int templateId, bool currentViewOnly) =>
        ApplyTemplateViewsAsync(templateId, currentViewOnly ? [Studio.Views.Kind(View)] : OfferedKinds);

    /// <summary>
    /// Takes a document template's views (null: every view offered), saving first. The design before it goes on the undo
    /// stack, so the whole apply is one undo step.
    /// </summary>
    public async Task<bool> ApplyTemplateViewsAsync(int templateId, IReadOnlyList<ViewKind?>? views)
    {
        Ghost = null;
        if (!await SavedFirstAsync()) return false;
        return await RunAsync(async api =>
        {
            var design = await api.ApplyTemplateAsync(PostId, new ApplyRequest
            {
                Version = Design!.Version,
                TemplateId = templateId,
                Views = views is null ? null : [.. views]
            });
            TakeDesign(design, clearHistory: false);
            await _toast(L["Template applied."], "success");
            RaiseSaved();
        });
    }

    public async Task<bool> SaveAsTemplateAsync(string name, string? description, bool makeDefault)
    {
        if (!await SavedFirstAsync()) return false;
        return await RunAsync(async api =>
        {
            await api.SaveDesignAsTemplateAsync(PostId, new SaveAsTemplateRequest { Name = name, Description = description, MakeDefault = makeDefault });
            Templates = await api.ListDocumentTemplatesAsync(Workspace!.Post.Kind);
            await _toast(L["Saved as the template \"{0}\".", name], "success");
        });
    }

    public Task<bool> SetDefaultAsync(int templateId, bool isDefault) => RunAsync(async api =>
    {
        await api.SetDefaultTemplateAsync(templateId, new DefaultRequest { IsDefault = isDefault });
        Templates = await api.ListDocumentTemplatesAsync(Workspace!.Post.Kind);
    });

    public async Task<bool> PublishAsync()
    {
        if (!CanPublishNow || !await SavedFirstAsync()) return false;
        var published = await RunAsync(async api =>
        {
            var republished = Design!.Published is not null;
            Design = await api.PublishDesignAsync(PostId, new PublishRequest { Version = Design!.Version, Culture = Culture });
            await _toast(L["Design published."], "success");
            PageSaved?.Invoke();
            Commit(ModularBlazor.Abstractions.Shell.StudioCommitKinds.Published, ModularBlazor.Abstractions.Shell.StudioCommitTargets.Design, republished);
        });
        // The workflow may have moved since it was last asked: the button follows at once.
        if (!published) await VerifyRightsAsync();
        // The publish check's warnings (e.g. a JSON-LD without an image) stand in Problems: the same check the server ran, of
        // the views just published, so the panel does not say "not checked yet". A refusal keeps its own message instead.
        if (published) await CheckAsync();
        return published;
    }

    public async Task<bool> UnpublishAsync()
    {
        if (!CanPublish || !await SavedFirstAsync()) return false;
        return await RunAsync(async api =>
        {
            Design = await api.UnpublishDesignAsync(PostId, new UnpublishRequest { Version = Design!.Version });
            await _toast(L["The published design is down."], "success");
            Commit(ModularBlazor.Abstractions.Shell.StudioCommitKinds.Unpublished, ModularBlazor.Abstractions.Shell.StudioCommitTargets.Design);
        });
    }

    // ───────────── hot reload ─────────────

    /// <summary>
    /// The feed rows after which the rights are read again: what changes a content's lock, assignee or stage (and so its rich
    /// text right), which contents the post uses, or the post's unit, press and categories (its scopes).
    /// </summary>
    public static IReadOnlySet<string> RightsRows { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "content.lock-changed", "content.assigned", "content.state-changed", "content.attached", "content.detached",
        "post.changed", "post.state-changed"
    };

    /// <summary>Moves when the post's workflow may have changed (pushed, rejoined, or the safety read): the Workflow pane reads it again.</summary>
    public long WorkflowVersion { get; private set; }

    /// <summary>
    /// What a nudge of <see cref="StudioHotReload.Nudged"/> does: reads the rights again (when the studio has them) and
    /// tells the Workflow pane to read the workflow again. Replaces the studio's rights and workflow timers.
    /// </summary>
    public async Task RefreshPushedAsync(CancellationToken ct = default)
    {
        if (Rights is not null) await VerifyRightsAsync(ct);
        WorkflowVersion++;
        Notify();
    }

    /// <summary>
    /// Reads the post's change feed since the last event (<c>?after=</c>). When contents or the post changed, reloads the
    /// post (the design, the edits and the selection stay) and checks again. Returns whether anything changed.
    /// <see cref="StudioHotReload"/> calls it on a live message, after a reconnect or a gap, and on each polling tick.
    /// </summary>
    public async Task<bool> CatchUpAsync(CancellationToken ct)
    {
        if (Workspace is null) return false;
        FeedPage page;
        var events = new List<FeedEvent>();
        try
        {
            var after = LastEvent;
            do
            {
                page = await _api().GetPostEventsAsync(PostId, after, ct);
                events.AddRange(page.Events);
                after = page.Last;
            } while (page.More && !ct.IsCancellationRequested);
            LastEvent = after;
        }
        catch (ContentDesignerApiException e) when (e.StatusCode == 403 && Rights?.CanArrange == true)
        {
            await VerifyRightsAsync(ct);
            return false;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return false; // the next nudge or tick tries again; the toolbar shows nothing for a missed read
        }
        if (events.Count == 0) return false;

        Activity.InsertRange(0, events.AsEnumerable().Reverse());
        if (Activity.Count > ActivityKept) Activity.RemoveRange(ActivityKept, Activity.Count - ActivityKept);
        var refused = false;
        foreach (var e in events) refused |= Refusals.Apply(e, NodeOf);
        // A refusal or a lock changes nothing in a content, so those are not marked as changed.
        var changed = events.Where(e => e.Type is not ("content.validation-failed" or "content.lock-changed"))
            .Select(e => e.ContentId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        await ReloadPostAsync(changed);
        // A lock, an assignment, a stage or the post's scopes moved: the rights (rich text, arrange, publish) may have too.
        if (Rights is not null && events.Any(e => RightsRows.Contains(e.Type))) await VerifyRightsAsync(ct);
        Notify();
        // After a refusal, check at once: the designer's own findings then sit beside Content's.
        if (Report is not null || refused) await CheckAsync();
        return true;
    }

    // ───────────── calls ─────────────

    /// <summary>Runs API calls: busy state, a readable error (toast unless asked not to), and <see cref="Changed"/>.</summary>
    private int _lastStatus;

    public async Task<bool> RunAsync(Func<ContentDesignerClient, Task> call, bool toast = true)
    {
        Interlocked.Increment(ref _busy);
        Error = null;
        _lastStatus = 0;
        Notify();
        try
        {
            await call(_api());
            return true;
        }
        catch (Exception e)
        {
            Error = _describe(e);
            _lastStatus = e is ContentDesignerApiException failed ? failed.StatusCode : 0;
            if (e is ContentDesignerApiException { StatusCode: 422 } refusal)
                Refusals.Add(null, ContentRefusals.FromAnswer(AnswerOf(refusal)));
            // Refused after the server allowed it: the rights may have ended.
            if (e is ContentDesignerApiException { StatusCode: 403 } && Rights?.CanArrange == true) await VerifyRightsAsync();
            if (toast) await _toast(Error, "error");
            return false;
        }
        finally
        {
            Interlocked.Decrement(ref _busy);
            Notify();
        }
    }
}
