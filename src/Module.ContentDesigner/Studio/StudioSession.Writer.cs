using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// The Writer workspace's part of the session (Studio layout plan, S4): the layout is locked (shown read only, never hidden)
/// and the writer adds blocks inline from the contents the post already has, without the structure right.
/// </summary>
public sealed partial class StudioSession
{
    /// <summary>True while the Writer workspace is open (the new studio's page sets it); the classic studio never does.</summary>
    public bool WriterWorkspace { get; private set; }

    /// <summary>
    /// True while the layout is the designer's and shown read only: the Writer workspace without the <c>structure</c> right.
    /// A user with <c>structure</c> is never locked.
    /// </summary>
    public bool LayoutLocked => WriterWorkspace && !CanStructure;

    public void SetWriterWorkspace(bool on)
    {
        if (WriterWorkspace == on) return;
        WriterWorkspace = on;
        Notify();
    }

    /// <summary>The reason shown on a locked region or ad slot.</summary>
    public static string LockReason => L["Locked by the designer"].Value;

    /// <summary>Asked before a layout change (move, resize, drop of a region): true (and a toast) while the layout is locked.</summary>
    public bool LayoutRefused()
    {
        if (!LayoutLocked) return false;
        _ = _toast(L["Locked by the designer: the layout cannot be changed here."], "warning");
        return true;
    }

    /// <summary>
    /// The post's own contents the current view does not show yet, as parts with their labels: what a writer may add inline.
    /// Only content blocks of the post (never a new region, never a block kind the post lacks); empty while read only.
    /// </summary>
    public IReadOnlyList<(string Part, string Label)> AddableBlocks()
    {
        if (Workspace is not { } workspace || Current is not { } design || Locked) return [];
        // Contents the body shows already are in the page: nothing to add (the Contents tray says "via the body" for them).
        if (DesignEditor.FindPlacement(design, DesignEditor.Body) is not null) return [];
        return [.. workspace.Contents
            .Where(c => DesignEditor.FindPlacement(design, "content:" + c.ContentId) is null)
            .Select(c => ("content:" + c.ContentId, StudioText.Content(this, c.ContentId) is { Length: > 0 } text ? text : StudioText.Field(c.FieldKey)))];
    }

    /// <summary>
    /// Adds one of the post's contents to the current view after a part (or at the end of the page). It is an ordinary design
    /// edit (undoable) that takes the arrange right, not the structure one: the server checks it again when the design is
    /// saved, and what it refuses is shown as it says. False when nothing was added; the reason is a toast.
    /// </summary>
    public async Task<bool> AddWriterBlockAsync(string part, string? afterPart)
    {
        if (Views is null || Locked) return false;
        if (Palette.Parse(Palette.Part(part)) is not { Kind: PaletteKind.Part } || !DesignEditor.IsContent(part))
        {
            await _toast(L["Only the post's own blocks can be added here."], "warning");
            return false;
        }
        try
        {
            var design = DesignEditor.Resolve(Views, View);
            var after = afterPart is not null && NestedBlocks.IsNested(Document, afterPart) ? NestedBlocks.TopPart(Document, afterPart) : afterPart;
            // After the selected part, inside the selected region, else at the end of the page.
            var drop = after is not null && DesignEditor.IsRegion(after) && DesignEditor.FindRegion(design, DesignEditor.RegionId(after)) is not null
                ? new CanvasDrop("palette", null, Palette.Part(part), after, "inside")
                : after is not null && DesignEditor.Exists(design, after)
                    ? new CanvasDrop("palette", null, Palette.Part(part), after, "after")
                    : design.AllPlacements.Count > 0
                        ? new CanvasDrop("palette", null, Palette.Part(part), design.AllPlacements[^1].Part, "after")
                        : new CanvasDrop("palette", null, Palette.Part(part), design.AllRegions.Count > 0 ? DesignEditor.RegionPrefix + design.AllRegions[0].Id : null, "inside");
            var plan = DropPlanner.Plan(Views, View, drop, FieldOf, _ => null);
            return plan.Edit is { } edit && EditWith(edit);
        }
        catch (EditException e)
        {
            await _toast(e.Message, "warning");
            return false;
        }
    }
}
