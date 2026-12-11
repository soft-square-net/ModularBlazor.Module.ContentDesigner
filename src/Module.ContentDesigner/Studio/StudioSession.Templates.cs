using System.Text.Json.Nodes;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.Shell;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>A display shown on the canvas for a look only (the Templates pane's hover or focus), never in the design.</summary>
public sealed record GhostDisplay(string Part, string Display);

/// <summary>
/// The Templates pane (template library L3) on the session:
/// <list type="bullet">
/// <item>the ghost preview: a display the canvas shows on a content while a card is hovered or focused, drawn dashed;
/// it is not an edit (no undo step, nothing to save) and goes on leave, on Esc and on Apply;</item>
/// <item>applying a field template: the content's display in this view, or in every view, as one undo step;</item>
/// <item>"Save current look as template": the look (the display with this page's overrides moved in, by
/// <see cref="DisplayPromotion"/>, in memory) goes to DynamicFields' own dialog, which creates the display draft under its
/// own permission; the key it answers is applied and the overrides that moved come off, as one undo step;</item>
/// <item>post templates: applied through <c>apply-post-template</c> (built from the dry run) and saved through
/// <c>save-post-template</c>.</item>
/// </list>
/// The studio never calls DynamicFields here: lookups, registered dialogs and the rendering package only.
/// </summary>
public sealed partial class StudioSession
{
    /// <summary>The ghost preview on the canvas, or null.</summary>
    public GhostDisplay? Ghost { get; private set; }

    /// <summary>Whether the Templates pane is in the dock now (the Properties row opens it, else the picker dialog).</summary>
    public bool TemplatesPaneOpen { get; set; }

    /// <summary>Asked to bring the Templates pane forward (the page shows it in the dock).</summary>
    public event Action? TemplatesWanted;

    /// <summary>Brings the Templates pane forward, scoped to <paramref name="part"/> (selected first).</summary>
    public void ShowTemplates(string? part)
    {
        if (part is not null && Selected != part) Select(part);
        TemplatesWanted?.Invoke();
    }

    /// <summary>Shows a display on a content for a look (null clears it). Not an edit: undo and Dirty are untouched.</summary>
    public void SetGhost(string? part, string? display)
    {
        var ghost = part is not null && display is not null && DesignEditor.IsContent(part) ? new GhostDisplay(part, display) : null;
        if (Ghost == ghost) return;
        Ghost = ghost;
        Notify();
    }

    public void ClearGhost() => SetGhost(null, null);

    /// <summary>The views "All views" applies to: those with a design of their own that place the content (the others follow them).</summary>
    public IReadOnlyList<string> ViewsPlacing(DViews views, string part) =>
        [.. OfferedViews.Where(v => !views[v].Inherits && DesignEditor.FindPlacement(views[v], part) is not null)];

    /// <summary>
    /// A field template on a content: its display in the current view, or in every view that places it. One edit, so one
    /// undo step; the ghost goes.
    /// </summary>
    public bool ApplyDisplay(string part, string display, bool allViews)
    {
        Ghost = null;
        var key = display == BlockDisplayChoice.DefaultDisplay ? null : display;
        var view = View;
        return Edit(v =>
        {
            var targets = allViews ? ViewsPlacing(v, part) : [view];
            if (targets.Count == 0) targets = [view];
            foreach (var target in targets) v = DesignEditor.SetDisplay(v, target, part, key);
            return v;
        }, part);
    }

    /// <summary>The look a content has now: its shown display's trees with this page's overrides moved in (nothing saved).</summary>
    public (JsonObject Trees, PromotionResult Result, string Display)? CurrentLook(string part)
    {
        if (Views is not { } views || Document is null || !DesignEditor.IsContent(part)) return null;
        var contentId = part["content:".Length..];
        if (Document.Contents.FirstOrDefault(b => b.Id == contentId) is not { } block) return null;
        var key = DisplayOf(part);
        if (Displays?.Shown(block, key) is not { } shown) return null;
        var trees = DisplayEdit.FromStarter(block.FieldKey, shown).Trees;
        var result = DisplayPromotion.Promote(trees,
            v => DesignEditor.FindPlacement(DesignEditor.Resolve(views, v), part) is { } p && (p.Display ?? BlockDisplayChoice.DefaultDisplay) == key ? p : null,
            v => DesignEditor.SourceOf(views, v));
        return (result.Trees, result, key);
    }

    /// <summary>
    /// "Save current look as template…": opens DynamicFields' <c>save-display-draft</c> with the content's look and
    /// suggested titles; on save, the new display is applied where the old one showed and the moved overrides come off
    /// (one undo step). Null when canceled, refused, or the dialog is not available.
    /// </summary>
    public async Task<SavedDisplayDraft?> SaveLookAsTemplateAsync(IModuleDialogs dialogs, string part)
    {
        if (!dialogs.IsAvailable(DisplayLibrary.SaveDraftDialog) || !DesignEditor.IsContent(part)) return null;
        if (Locked)
        {
            await _toast(L["The design is read only now: you may not change it."], "warning");
            return null;
        }
        if (CurrentLook(part) is not { } look || FieldOf(part["content:".Length..]) is not { } field)
        {
            await _toast(L["This block's display is not loaded yet: try again in a moment."], "info");
            return null;
        }
        var title = new Dictionary<string, string>
        {
            ["ar"] = L["{0} (copy)", look.Display].Value,
            ["en"] = look.Display + " (copy)"
        };
        DialogResult answer;
        try
        {
            answer = await dialogs.ShowAsync(DisplayLibrary.SaveDraftDialog, new
            {
                field,
                trees = look.Trees,
                title,
                culture = Culture ?? "ar",
                dir = Direction ?? "rtl"
            }, new DialogOptions { Title = L["Save current look as template"] });
        }
        catch (ModuleDialogException e)
        {
            await _toast(e.Message, "error");
            return null;
        }
        if (answer.Canceled || answer.As<SavedDisplayDraft>() is not { Key.Length: > 0 } saved) return null;
        if (!BlockDisplayChoice.IsKey(saved.Key)) return null;
        var moved = look.Result.Moved;
        var shownKey = look.Display;
        var applied = Edit(v =>
        {
            foreach (var view in OfferedViews)
                if (!v[view].Inherits && DesignEditor.FindPlacement(v[view], part) is { } p && (p.Display ?? BlockDisplayChoice.DefaultDisplay) == shownKey)
                    v = DesignEditor.SetDisplay(v, view, part, saved.Key);
            return look.Result.Changed ? DesignEditor.RemoveMoved(v, part, moved) : v;
        }, part);
        if (applied) DisplayWasSaved(saved.Field, saved.Key, part);
        await _toast(L["Saved as the template {0} (a draft in DynamicFields) and applied here.", saved.Key], "success");
        return saved;
    }

    /// <summary>
    /// A post template, applied after its confirmation window (<c>apply-post-template</c>, built from the dry run): the
    /// window only confirms, then the studio applies it through its own session, so the result is one undo step.
    /// </summary>
    public async Task<bool> ApplyPostTemplateAsync(IModuleDialogs dialogs, int templateId)
    {
        if (!dialogs.IsAvailable(TemplateLibrary.ApplyDialog) || !await SavedFirstAsync() || Design is null) return false;
        DialogResult answer;
        try
        {
            answer = await dialogs.ShowAsync(TemplateLibrary.ApplyDialog,
                new ApplyParameters(PostId, templateId, Design.Version, [.. OfferedViews.Select(v => v.ToLowerInvariant())], ApplyOnConfirm: false),
                new DialogOptions { Title = L["Apply a post template"] });
        }
        catch (ModuleDialogException e)
        {
            await _toast(e.Message, "error");
            return false;
        }
        if (answer.Canceled || answer.As<ApplyAnswer>() is not { } confirmed) return false;
        var views = TemplateLibrary.Views(confirmed.Views);
        if (views is null) return false;
        return await ApplyTemplateViewsAsync(templateId, views);
    }

    /// <summary>"Save this post's design as template": <c>save-post-template</c>, with the post saved first.</summary>
    public async Task<bool> SavePostTemplateAsync(IModuleDialogs dialogs)
    {
        if (!dialogs.IsAvailable(TemplateLibrary.SaveDialog) || !await SavedFirstAsync()) return false;
        try
        {
            var answer = await dialogs.ShowAsync(TemplateLibrary.SaveDialog, new SaveParameters(PostId),
                new DialogOptions { Title = L["Save this post's design as template"] });
            if (answer.Canceled) return false;
            if (Workspace is { } workspace) await RunAsync(async api => Templates = await api.ListDocumentTemplatesAsync(workspace.Post.Kind), toast: false);
            Notify();
            return true;
        }
        catch (ModuleDialogException e)
        {
            await _toast(e.Message, "error");
            return false;
        }
    }

    /// <summary>
    /// "القالب" in Properties with the pane closed: DynamicFields' display picker for the content's field; the display
    /// picked is applied in this view (one undo step).
    /// </summary>
    public async Task<bool> PickDisplayAsync(IModuleDialogs dialogs, string part)
    {
        if (!dialogs.IsAvailable(DisplayLibrary.PickDialog) || !DesignEditor.IsContent(part) || FieldOf(part["content:".Length..]) is not { } field)
            return false;
        PickerResult? picked;
        try
        {
            var answer = await dialogs.ShowAsync(DisplayLibrary.PickDialog,
                new PickerParameters(Selected: [DisplayLibrary.Id(field, DisplayOf(part))], Values: [field]),
                new DialogOptions { Title = L["Choose a template"] });
            picked = answer.Canceled ? null : answer.As<PickerResult>();
        }
        catch (ModuleDialogException e)
        {
            await _toast(e.Message, "error");
            return false;
        }
        if (picked?.Ids is not [var id, ..]) return false;
        var key = id[(id.LastIndexOf('/') + 1)..];
        return BlockDisplayChoice.IsKey(key) && ApplyDisplay(part, key, allViews: false);
    }
}
