using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Share.All;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// The blocks other modules add to the studio (<c>[assembly: StudioBlockContribution]</c>, read from the module's metadata like a
/// dock panel): a toolbox entry that adds a block of a template of the studio's catalog, and the editor the Properties pane
/// mounts for the selected block of that template. The studio knows the template (its check, its markup, the permission an edit
/// needs); the module only supplies the authoring side. Pure, so the rules are tested without a browser.
/// </summary>
public static class BlockContributions
{
    /// <summary>The contributions the user's catalog lists for this studio whose template the studio's catalog knows (a template it does not know cannot be checked or drawn).</summary>
    public static IReadOnlyList<ShellContribution> Offered(IStudioBlocks? blocks) =>
        blocks is null ? [] : [.. blocks.BlocksFor(StudioKeys.Studio).Where(c => BlockCatalog.IsTemplate(c.TemplateId))];

    /// <summary>The contribution for a template, or null.</summary>
    public static ShellContribution? For(IStudioBlocks? blocks, string template) =>
        Offered(blocks).FirstOrDefault(c => string.Equals(c.TemplateId, template, StringComparison.Ordinal));

    /// <summary>
    /// Why the user cannot change blocks of this template in the view now; null when they can. The server decides in the end
    /// (it refuses a save without the permission); this is what the Studio says before it asks.
    /// </summary>
    public static string? WhyNotChange(StudioSession session, string template)
    {
        if (session.Locked) return L["The design is read only now: you may not change it."];
        if (BlockCatalog.RequiredPermission(template) is { } permission && !session.HoldsBlockPermission(permission))
            return BlockGuard.Reason(permission);
        return null;
    }

    /// <summary>Why the toolbox cannot add a block of this template now (and where a click would put it); null when it can.</summary>
    public static string? WhyNotAdd(StudioSession session, string template, string? targetRegion)
    {
        if (WhyNotChange(session, template) is { } why) return why;
        if (!session.CanStructure) return L["You may not add or remove blocks here (contentdesigner.structure)."];
        if (session.IsLinked(session.View) && session.BaseOf(session.View) is { } baseView)
            return L["This view follows the {0} view. Copy it first to add a block here.", Views.Label(baseView)];
        if (BlockCatalog.Starter(template) is null) return L["This block cannot be added from the toolbox."];
        if (targetRegion is null) return L["Select a region first"];
        return null;
    }

    /// <summary>
    /// The text of an entry in the Studio's language: the module's own translation of its title (the host gives it as
    /// <see cref="ShellContribution.LocalTitle"/>), else the studio's name for the template.
    /// </summary>
    public static string TitleOf(ShellContribution contribution) =>
        contribution.LocalTitle is { Length: > 0 } title && title != contribution.Title ? title : StudioText.BlockLabel(contribution.TemplateId) is var label && label != contribution.TemplateId ? label : contribution.LocalTitle;
}
