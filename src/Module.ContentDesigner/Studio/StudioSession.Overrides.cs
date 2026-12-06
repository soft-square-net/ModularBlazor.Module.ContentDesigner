using System.Text.Json;
using System.Text.Json.Nodes;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>Words selected in a rich text value on the canvas: the part, the value's key, the range of its text and the words.</summary>
public sealed record TextSelection(string Part, string Property, int Start, int End, string Text);

/// <summary>
/// The canvas toolbar (SEO rollout wave 7a): the placement's overrides in the current view (or all views), "Save to
/// display draft", the edit display mode, and bold, italic and link on a rich text value.
/// <list type="bullet">
/// <item>Overrides are design edits: undo, unsaved until the design is saved.</item>
/// <item>"Save to display draft" and the edit display mode write the display's draft in DynamicFields at once (they are the
/// display's, not this page's); the overrides that moved come off the placement as one design edit.</item>
/// <item>Text formatting is a content edit, saved through Content at once like any value edit (not the design's undo).</item>
/// </list>
/// </summary>
public sealed partial class StudioSession
{
    /// <summary>Where display drafts are read and written (DynamicFields); null: the studio can't change displays.</summary>
    public IDisplayDrafts? DisplayDrafts { get; set; }

    /// <summary>The displays the canvas has loaded (its catalog), shared so a saved draft shows at once.</summary>
    public StudioDisplays? Displays { get; set; }

    /// <summary>What the toolbar acts on: the selection, or one node inside it the pointer picked.</summary>
    public OverrideTarget? Target => _target is { } t && t.Part == Selected ? t : Selected is { } part && !DesignEditor.IsRegion(part) ? new OverrideTarget(part) : null;

    private OverrideTarget? _target;

    /// <summary>Whether toolbar edits apply to every view ("All views") instead of the current one.</summary>
    public bool AllViews { get; private set; }

    /// <summary>Words selected in a rich text value of the selection (the toolbar offers bold, italic and link).</summary>
    public TextSelection? Selection { get; private set; }

    /// <summary>The display being edited (the edit display mode), or null.</summary>
    public DisplayEdit? EditingDisplay { get; private set; }

    /// <summary>Raised when a display's draft changed here: the canvas loads it again.</summary>
    public event Action<string, string>? DisplaySaved;

    public void SetAllViews(bool all)
    {
        AllViews = all;
        Notify();
    }

    /// <summary>The canvas picked a node inside a block (null node: the block itself).</summary>
    public void PickNode(string part, string? node, string? role, string? property)
    {
        if (part != Selected) Select(part);
        _target = node is null ? null : new OverrideTarget(part, node, role, property);
        if (EditingDisplay is { } edit && edit.Part == part) edit.Select(node);
        Notify();
    }

    public void SelectText(TextSelection? selection)
    {
        if (Selection == selection) return;
        Selection = selection;
        Notify();
    }

    /// <summary>
    /// What the canvas toolbar offers on a target: the style tools when the view places it, and bold, italic and link
    /// when words of one of its rich text values are selected (a content in the body or inside another has only those).
    /// </summary>
    public (bool Styled, TextSelection? Words) ToolbarShows(OverrideTarget target) =>
        (Current is { } design && DesignEditor.FindPlacement(design, target.Part) is not null,
         Selection is { } s && s.Part == target.Part && IsRichText(s.Part, s.Property) ? s : null);

    // ───────────── overrides ─────────────

    public bool SetOverride(string token, string? value) =>
        Target is { } target && Edit(v => DesignEditor.SetOverride(v, View, target, token, value, AllViews), target.Part);

    public bool SetTargetHidden(bool hidden) =>
        Target is { } target && Edit(v => DesignEditor.SetTargetHidden(v, View, target, hidden, AllViews), target.Part);

    public bool ClearOverrides() =>
        Target is { } target && Edit(v => DesignEditor.ClearOverrides(v, View, target, AllViews), target.Part);

    /// <summary>
    /// The values the toolbar offers for a token on a target: a node of a display takes the shared vocabulary; a content
    /// as a whole only what its field's styles allow (the design's check says the same); a post value or the body any.
    /// </summary>
    public IReadOnlyList<string> OverrideValues(OverrideTarget target, string token)
    {
        if (token == Tokens.Weight) return Tokens.Weights;
        if (!Tokens.Values.TryGetValue(token, out var all)) return [];
        if (target.Node is null && DesignEditor.IsContent(target.Part) && Workspace is { } workspace
            && workspace.Contents.FirstOrDefault(c => c.ContentId == target.Part["content:".Length..]) is { } content
            && workspace.FieldStyles.TryGetValue(content.FieldKey, out var styles))
            return styles.TryGetValue(token, out var allowed) ? [.. all.Where(allowed.Contains)] : [];
        return all;
    }

    /// <summary>The display key a content shows through in the current view (its placement's, else the field's default).</summary>
    public string DisplayOf(string part) =>
        Current is { } design && DesignEditor.FindPlacement(design, part)?.Display is { } display ? display : BlockDisplayChoice.DefaultDisplay;

    /// <summary>
    /// "Save to display draft": the placement's overrides (every view that shows the same display) move into the display's
    /// draft, so every page using it gets them once it is published. What a display can't hold stays (and is said).
    /// </summary>
    public async Task<bool> PromoteAsync(string part)
    {
        if (Views is not { } views || Document is null || DisplayDrafts is not { } drafts || !DesignEditor.IsContent(part)) return false;
        if (Locked)
        {
            await _toast(L["The design is read only now: you may not change it."], "warning");
            return false;
        }
        var contentId = part["content:".Length..];
        if (Document.Contents.FirstOrDefault(b => b.Id == contentId) is not { } block) return false;
        var key = DisplayOf(part);
        var placements = Studio.Views.All.ToDictionary(v => v, v => DesignEditor.FindPlacement(DesignEditor.Resolve(views, v), part));
        if (placements.Values.All(p => p is null || !p.HasOverrides))
        {
            await _toast(L["This block has no overrides to save."], "info");
            return false;
        }
        PromotionResult? result = null;
        var ok = await RunAsync(async _ =>
        {
            var draft = await LoadDraftAsync(drafts, block, key);
            result = DisplayPromotion.Promote(draft.Trees,
                v => placements[v] is { } p && (p.Display ?? BlockDisplayChoice.DefaultDisplay) == key ? p : null,
                v => DesignEditor.SourceOf(views, v));
            if (!result.Changed) return;
            await drafts.SaveAsync(draft with { Trees = result.Trees });
        });
        if (!ok || result is null) return false;
        if (!result.Changed)
        {
            await _toast(result.Kept.FirstOrDefault()?.Reason ?? L["Nothing could move into the display."], "info");
            return false;
        }
        Edit(v => DesignEditor.RemoveMoved(v, part, result.Moved), part);
        DisplaySaved?.Invoke(block.FieldKey, key);
        await _toast(result.Kept.Count == 0
            ? L["Saved to the draft of the display {0}. Publish it to show it on every page.", key]
            : L["Saved to the draft of the display {0}; {1} stay on this page (see the toolbar). Publish the display to show it on every page.", key, result.Kept.Count],
            "success");
        return true;
    }

    /// <summary>The display's draft; the library's starter display (as a new display) when the tenant has none of that key.</summary>
    private async Task<DisplayDraft> LoadDraftAsync(IDisplayDrafts drafts, soft.square.net.ContentDesigner.Rendering.Model.RenderBlock block, string key)
    {
        if (await drafts.GetAsync(block.FieldKey, key) is { } draft) return draft;
        if (Displays?.Shown(block, key) is { } shown)
            return DisplayEdit.FromStarter(block.FieldKey, shown);
        throw new DisplayDraftException(L["{0} has no display '{1}' to save to.", StudioText.Field(block.FieldKey), key]);
    }

    // ───────────── the edit display mode ─────────────

    /// <summary>Opens the display a content shows through in this view for editing (Structure and Properties follow it).</summary>
    public async Task<bool> OpenDisplayEditAsync(string part)
    {
        if (Document is null || DisplayDrafts is not { } drafts || !DesignEditor.IsContent(part)) return false;
        if (Document.Contents.FirstOrDefault(b => b.Id == part["content:".Length..]) is not { } block) return false;
        var key = DisplayOf(part);
        DisplayEdit? edit = null;
        var roles = DisplayEdit.RolesOf(Displays?.Catalog.Field(block.FieldKey, block.FieldVersion));
        if (!await RunAsync(async _ => edit = new DisplayEdit(block.Id, block.FieldKey, block.FieldVersion, await LoadDraftAsync(drafts, block, key), roles)))
            return false;
        EditingDisplay = edit;
        if (Selected != part) Selected = part;
        Notify();
        return true;
    }

    /// <summary>Leaves the edit display mode (unsaved display edits are dropped; the caller asks first).</summary>
    public void CloseDisplayEdit()
    {
        EditingDisplay = null;
        Notify();
    }

    /// <summary>Runs an edit of the display being edited; a refused one says why.</summary>
    public bool EditDisplay(Action<DisplayEdit> change)
    {
        if (EditingDisplay is not { } edit) return false;
        try { change(edit); }
        catch (EditException e)
        {
            _ = _toast(e.Message, "warning");
            return false;
        }
        Notify();
        return true;
    }

    public Task<bool> SaveDisplayEditAsync() => DisplayCallAsync(async (drafts, edit) =>
    {
        edit.Saved(await drafts.SaveAsync(edit.ToSave()));
        await _toast(L["The display's draft is saved. Publish it to show it on every page."], "success");
    });

    /// <summary>Publishes the display's draft (saved first when edited): the same action and right as in the field builder.</summary>
    public Task<bool> PublishDisplayEditAsync() => DisplayCallAsync(async (drafts, edit) =>
    {
        if (edit.Dirty || edit.IsNew) edit.Saved(await drafts.SaveAsync(edit.ToSave()));
        edit.Saved(await drafts.PublishAsync(edit.Field, edit.Key, edit.Loaded.Version));
        await _toast(L["The display {0} is published: every page showing it has it now.", edit.Key], "success");
    });

    private async Task<bool> DisplayCallAsync(Func<IDisplayDrafts, DisplayEdit, Task> call)
    {
        if (EditingDisplay is not { } edit || DisplayDrafts is not { } drafts) return false;
        var ok = await RunAsync(_ => call(drafts, edit));
        if (ok) DisplaySaved?.Invoke(edit.Field, edit.Key);
        return ok;
    }

    // ───────────── text formatting ─────────────

    /// <summary>The value's kind when it is one rich text a content holds (the toolbar formats only those).</summary>
    public bool IsRichText(string part, string property)
    {
        if (!DesignEditor.IsContent(part) || Workspace is not { } workspace) return false;
        var content = workspace.Contents.FirstOrDefault(c => c.ContentId == part["content:".Length..]);
        return content is not null && workspace.BlockFields is { } fields && fields.TryGetValue(content.FieldKey, out var defs)
            && defs.Any(d => d.Key == property && d.Kind == "RichText" && d.Multiple != true);
    }

    /// <summary>Whether the selected words have a format already (the button shows pressed).</summary>
    public bool SelectionHas(TextFormat format) =>
        Selection is { } s && ValueOf(s) is { } html && RichTextFormat.Has(html, s.Start, s.End, s.Text, format);

    /// <summary>
    /// Bold, italic or a link (null <paramref name="href"/>: off) on the selected words: a change of the content's value,
    /// saved through Content at once (its draft, review and translation rules apply; Content decides who may).
    /// </summary>
    public async Task<bool> FormatTextAsync(TextFormat format, string? href = null)
    {
        if (Selection is not { } s || Document is null || !IsRichText(s.Part, s.Property)) return false;
        var contentId = s.Part["content:".Length..];
        if (StudioThumbs.Block(Document, contentId) is not { } block || ValueOf(s) is not { } html) return false;
        if (LockedByOther(s.Part) is { } held)
        {
            await _toast(StudioText.Lock(held), "warning");
            return false;
        }
        if (!CanFormat(contentId, format))
        {
            await _toast(RichTextOf(contentId) == "basic" ? L["Links need the full rich text right."] : L["You may not format rich text here."], "warning");
            return false;
        }
        string formatted;
        try { formatted = RichTextFormat.Apply(html, s.Start, s.End, s.Text, format, href); }
        catch (EditException e)
        {
            await _toast(e.Message, "warning");
            return false;
        }
        if (formatted == html) return true;
        var values = block.Content.ValueKind == JsonValueKind.Object ? JsonNode.Parse(block.Content.GetRawText())!.AsObject() : [];
        values[s.Property] = formatted;
        var saved = await EditContentValuesAsync(contentId, JsonSerializer.SerializeToElement(values), block.Content);
        if (saved) Selection = null;
        return saved;
    }

    private string? ValueOf(TextSelection s) =>
        Document is { } document && StudioThumbs.Block(document, s.Part["content:".Length..])?.Content is { ValueKind: JsonValueKind.Object } values
        && values.TryGetProperty(s.Property, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
