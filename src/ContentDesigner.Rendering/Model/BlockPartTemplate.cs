using System.Collections.Concurrent;
using System.Text.Json;

namespace soft.square.net.ContentDesigner.Rendering.Model;

/// <summary>
/// One template of the block catalog (a <c>block:{id}</c> part a design holds itself): its id, the check of its data, the
/// Razor component that writes it on the web and (when it has one) on AMP, and the permission an edit of it needs.
/// <para><see cref="Check"/> returns the data cut down to what the template knows, or null with a reason. A template with
/// no <see cref="AmpComponent"/> is left out of AMP pages. <see cref="RequiredPermission"/> is a permission name only
/// (<c>ads.place</c> for <c>ad-slot</c>): the content designer never references the module that owns it, it asks the platform
/// whether the caller holds it. <see cref="Category"/> groups templates (<c>ads</c>): a render asked for no ads leaves
/// the whole category out. <see cref="Starter"/> is the data a new block of the template starts with (JSON text), for a toolbox
/// that adds one before anything is chosen; a template without one is added by its own editor or panel.</para>
/// </summary>
/// <param name="Component">Takes <c>Node</c> (<see cref="TemplateNode"/>) and <c>Culture</c> (string) parameters.</param>
public sealed record BlockPartTemplate(
    string Id,
    Func<JsonElement, (JsonElement? Data, string Reason)> Check,
    Type Component,
    Type? AmpComponent,
    string? RequiredPermission = null,
    string? Category = null,
    string? Starter = null);

/// <summary>The categories the catalog's templates use.</summary>
public static class BlockCategories
{
    /// <summary>Ad slots: <c>ads=none</c> on a render route leaves them out.</summary>
    public const string Ads = "ads";

    /// <summary>Widget areas (Widgets W3): not an ad, so <c>ads=none</c> keeps them.</summary>
    public const string Widgets = "widgets";
}

/// <summary>
/// The registry behind <see cref="BlockCatalog"/>: the built-in templates (<c>related-links</c>, <c>ad-slot</c>) and the ones a
/// client module adds with <see cref="Register"/>. Adding a template is one registration: the checks, the renderer and the
/// rights all read it from here.
/// </summary>
internal static class BlockRegistry
{
    private static readonly object Gate = new();
    private static readonly List<BlockPartTemplate> All = [];
    private static readonly ConcurrentDictionary<string, BlockPartTemplate> ById = new(StringComparer.Ordinal);

    static BlockRegistry()
    {
        Register(new BlockPartTemplate(BlockCatalog.RelatedLinks, BlockCatalog.CheckLinksData, typeof(RelatedLinksView), typeof(RelatedLinksView)));
        Register(new BlockPartTemplate(BlockCatalog.AdSlot, AdSlot.Check, typeof(AdSlotView), null, AdSlot.RequiredPermission, BlockCategories.Ads,
            """{ "slot": "top-banner", "kind": "top-banner" }"""));
        Register(new BlockPartTemplate(BlockCatalog.WidgetArea, WidgetArea.Check, typeof(WidgetAreaView), typeof(WidgetAreaAmpView), WidgetArea.RequiredPermission,
            BlockCategories.Widgets, """{ "area": "post.sidebar" }"""));
    }

    public static IReadOnlyList<BlockPartTemplate> Templates { get { lock (Gate) return [.. All]; } }

    public static BlockPartTemplate? Find(string? id) => id is not null && ById.TryGetValue(id, out var template) ? template : null;

    /// <summary>Adds a template, or replaces the one with the same id (a module that loads twice).</summary>
    public static void Register(BlockPartTemplate template)
    {
        if (!AdSlot.IsId(template.Id)) throw new ArgumentException($"'{template.Id}' is not a template id (lowercase words joined by '-').", nameof(template));
        lock (Gate)
        {
            var at = All.FindIndex(t => t.Id == template.Id);
            if (at >= 0) All[at] = template; else All.Add(template);
            ById[template.Id] = template;
        }
    }
}
