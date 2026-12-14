using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Share.All;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// What the signed-in user may do in the new studio, as the post's rights say it (<see cref="PostRightsDto"/>): the five
/// permissions that decide the workspace and which panes are offered. With no rights at all nothing is on; a rights answer that leaves out
/// (an older server) <c>structure</c>, <c>views</c> and <c>source</c> on (as the session does) and <c>layouts.manage</c> off, so nobody is
/// promoted to Admin by a missing answer.
/// </summary>
public sealed record StudioGrants(bool Arrange, bool Structure, bool Views, bool Source, bool ManageLayouts)
{
    public static StudioGrants Of(PostRightsDto? rights) => rights is null
        ? new StudioGrants(false, false, false, false, false)
        : new StudioGrants(rights.CanArrange, rights.CanStructure != false, rights.CanViews != false, rights.CanSource != false,
            rights.CanManageLayouts == true);
}

/// <summary>Where a pane sits in a workspace's default layout.</summary>
public enum PanePlace
{
    Left, Right, Bottom, Document, StripLeft, StripRight,
    /// <summary>The end side's second group, under <see cref="Right"/>: a pane the user wants in view next to Properties (Admin's Ad slots).</summary>
    RightLower
}

/// <summary>One pane the new studio offers in a workspace: the contribution, and where the workspace puts it.</summary>
public sealed record PlacedPane(ShellContribution Pane, PanePlace Place);

/// <summary>
/// The new studio's workspaces (new studio layout plan, S3): a workspace is a named default layout. Editor, Designer and
/// Admin share the Workbench; the Writer's own layout (the Focus canvas) is S4, so the Writer gets the Editor's Workbench for
/// now, saved under its own key so S4 replaces it without touching the others.
/// <para>The user's workspace is the highest one their grants allow (Admin with <c>layouts.manage</c>; Designer with
/// <c>structure</c> and <c>views</c>; Editor with <c>arrange</c>; else Writer), and they may pick a lower one from the Layout
/// menu; the choice is kept in <c>IUserPreferences</c> (<see cref="PreferenceKey"/>). Panes are named by their local dock id
/// (what follows the last <c>:</c>), never by another module's types.</para>
/// </summary>
public static partial class StudioWorkspaces
{
    public const string Writer = "writer";
    public const string Editor = "editor";
    public const string Designer = "designer";
    public const string Admin = "admin";

    /// <summary>The preference key (module <c>contentdesigner</c>) that remembers the user's pick.</summary>
    public const string PreferenceKey = "studio.workspace";

    /// <summary>The tab's memory of a pick made while acting as another member, kept per person: one person's pick is never another's.</summary>
    public static string ActingKey(string baseKey, string? userId) => string.IsNullOrEmpty(userId) ? baseKey : $"{baseKey}/{userId}";

    /// <summary>Every workspace, the highest first.</summary>
    public static readonly IReadOnlyList<string> All = [Admin, Designer, Editor, Writer];

    public static bool IsWorkspace(string? id) => id is not null && All.Contains(id);

    /// <summary>The highest workspace the grants allow.</summary>
    public static string Highest(StudioGrants grants) =>
        grants.ManageLayouts ? Admin
        : grants is { Structure: true, Views: true } ? Designer
        : grants.Arrange ? Editor
        : Writer;

    /// <summary>The workspaces the user may use: the highest one and every lower one, highest first.</summary>
    public static IReadOnlyList<string> Offered(StudioGrants grants) => [.. All.Skip(All.ToList().IndexOf(Highest(grants)))];

    /// <summary>The workspace to open: the remembered one while the grants still allow it, else the highest.</summary>
    public static string Pick(StudioGrants grants, string? remembered) =>
        remembered is not null && Offered(grants).Contains(remembered) ? remembered : Highest(grants);

    /// <summary>The Alt+1…4 shortcuts: Writer, Editor, Designer, Admin; null for a workspace that is not offered.</summary>
    public static string? ByShortcut(int digit, StudioGrants grants)
    {
        var id = digit switch { 1 => Writer, 2 => Editor, 3 => Designer, 4 => Admin, _ => null };
        return id is not null && Offered(grants).Contains(id) ? id : null;
    }

    /// <summary>The last part of a dock id ("contentdesigner:canvas" → "canvas").</summary>
    public static string LocalId(string id) => id[(id.LastIndexOf(':') + 1)..];

    // ───────────── permissions of the panes ─────────────

    /// <summary>
    /// Whether the user may use a pane at all. A pane they may not use is not offered (hidden, never shown disabled): the
    /// Blocks palette needs <c>structure</c>; Outputs, JSON-LD and Formats need <c>source</c>. Other modules' panes carry
    /// their own <c>Permissions</c>, which the shell checks.
    /// </summary>
    public static bool Allows(ShellContribution pane, StudioGrants grants) => LocalId(pane.Id) switch
    {
        "toolbox" => grants.Structure,
        "output" or "jsonld" or "formats" => grants.Source,
        "allviews" => grants.Views,
        "layouts" => grants.ManageLayouts,
        _ => true
    };

    // ───────────── the Workbench ─────────────

    private sealed record Spec(string[] Left, string[] Documents, string[] Bottom, string[] Right, string[] StripLeft, string[] StripRight, string[]? RightLower = null);

    // Plan table ("Workspaces and the pane × role table"): ● opens, ○ is folded into a side strip, — is not offered.
    // The SEO pane is found by Module.Seo's pane id (SeoPanels.IsSeo) and called "seo" here; the AI pane's local id is "ai".
    private const string SeoPane = "seo";
    // The Ads module's "Ad slots" pane (its DockPanel "adslots"): the Designer and Admin open it, the Editor has it folded into the strip
    // (the pane is read only for a user without ads.place), the Writer has none: ads reach the Writer through Problems and the checklist.
    private const string AdSlotsPane = "adslots";
    private static readonly Spec EditorSpec = new(
        Left: ["contents", "structure"],
        Documents: ["canvas"],
        Bottom: ["problems", "workflow", "activity"],
        Right: ["properties", "ai", SeoPane, "history"],
        StripLeft: ["templates"],
        StripRight: ["toolbox", AdSlotsPane]);

    private static readonly Spec DesignerSpec = new(
        Left: ["structure", "toolbox", "templates"],
        Documents: ["canvas", "output", "allviews"],
        Bottom: ["problems", "jsonld", "formats"],
        Right: ["properties", "ai", SeoPane, AdSlotsPane, "history"],
        StripLeft: ["contents"],
        StripRight: ["workflow", "activity"]);

    private static readonly Spec AdminSpec = new(
        Left: ["contents", "structure", "toolbox", "templates"],
        Documents: ["canvas", "output", "allviews"],
        Bottom: ["problems", "workflow", "activity", "jsonld", "formats"],
        // Six tabs in one narrow group spilled into its overflow menu and hid Ad slots next to Properties (A2-7 D2): the end side is two
        // groups, Properties with its companions over the Ad slots and the Layout manager, so Ad slots and Properties are both in view.
        Right: ["properties", "history", "ai", SeoPane],
        StripLeft: [],
        StripRight: [],
        RightLower: [AdSlotsPane, "layouts"]);


    private static Spec SpecOf(string workspace) => workspace switch
    {
        Admin => AdminSpec,
        Designer => DesignerSpec,
        Writer => WriterSpec,
        _ => EditorSpec
    };

    /// <summary>The panes the workspace offers the user, in catalog order, each with its place; the ones they may not use are left out.</summary>
    public static IReadOnlyList<PlacedPane> Catalog(string workspace, IEnumerable<ShellContribution> panes, StudioGrants grants)
    {
        var spec = SpecOf(workspace);
        var placed = new List<PlacedPane>();
        foreach (var pane in panes)
        {
            if (!Allows(pane, grants)) continue;
            var local = SpecId(pane);
            if (PlaceOf(spec, local) is { } place) placed.Add(new PlacedPane(pane, place));
            else if (!IsKnown(local)) placed.Add(new PlacedPane(pane, DeclaredPlace(pane))); // another module's pane: where it asks
        }
        // In the spec's order: a group of the built-in layout opens on its first pane (canvas, structure, properties).
        return [.. placed.OrderBy(p => RankOf(spec, SpecId(p.Pane)))];
    }

    /// <summary>The name a workspace's spec calls a pane by: Module.Seo's is "seo", Module.Ai's "assistant" is "ai".</summary>
    private static string SpecId(ShellContribution pane) =>
        SeoPanels.IsSeo(pane) ? "seo" : LocalId(pane.Id) is "assistant" ? "ai" : LocalId(pane.Id);

    private static int RankOf(Spec spec, string local)
    {
        foreach (var list in new[] { spec.Documents, spec.Left, spec.Right, spec.RightLower ?? [], spec.Bottom, spec.StripLeft, spec.StripRight })
            if (Array.IndexOf(list, local) is var at and >= 0) return at;
        return int.MaxValue;
    }

    private static readonly HashSet<string> Known = new(StringComparer.Ordinal)
    {
        "canvas", "output", "designer", "contents", "structure", "templates", "explorer", "toolbox", "properties", "problems",
        "activity", "workflow", "history", "jsonld", "formats", "ai", "seo", "adslots", "allviews", "layouts", WriterPanes.TaskRail, WriterPanes.Checklist
    };

    private static bool IsKnown(string local) => Known.Contains(local);

    private static PanePlace? PlaceOf(Spec spec, string local)
    {
        if (spec.Documents.Contains(local)) return PanePlace.Document;
        if (spec.Left.Contains(local)) return PanePlace.Left;
        if (spec.Right.Contains(local)) return PanePlace.Right;
        if (spec.RightLower?.Contains(local) == true) return PanePlace.RightLower;
        if (spec.Bottom.Contains(local)) return PanePlace.Bottom;
        if (spec.StripLeft.Contains(local)) return PanePlace.StripLeft;
        if (spec.StripRight.Contains(local)) return PanePlace.StripRight;
        return null;
    }

    private static PanePlace DeclaredPlace(ShellContribution pane) =>
        pane.Document ? PanePlace.Document
        : pane.Area == DockPanelAreas.Left ? PanePlace.Left
        : pane.Area == DockPanelAreas.Bottom ? PanePlace.Bottom
        : PanePlace.Right;

    /// <summary>
    /// The panes as the merge on load sees them (<see cref="DockLayouts.Merge"/>): a pane the workspace offers and the saved
    /// layout lacks is added to its area, a saved pane the user may not use (or the workspace does not offer) is dropped, so
    /// a hidden pane never comes back.
    /// </summary>
    public static IReadOnlyList<LayoutPane> MergeCatalog(IEnumerable<PlacedPane> panes) => [.. panes.Select(p => new LayoutPane(
        p.Pane.Id, p.Pane.LocalTitle,
        p.Place is PanePlace.Left or PanePlace.StripLeft ? "left" : p.Place == PanePlace.Bottom ? "bottom" : "right", // RightLower is the end side too
        p.Place == PanePlace.Document, LocalId(p.Pane.Id) is WriterPanes.TaskRail or WriterPanes.Checklist))];

    /// <summary>
    /// A phone's layout (S7 W2): one group holding every pane as a tab, the canvas first and active, then the other documents and the panes by area,
    /// the tabs along the bottom as the switcher. No splits, no strips: one pane at a time.
    /// </summary>
    public static object MobileLayout(IReadOnlyList<PlacedPane> panes)
    {
        var order = new[] { PanePlace.Document, PanePlace.Left, PanePlace.Right, PanePlace.RightLower, PanePlace.Bottom, PanePlace.StripLeft, PanePlace.StripRight };
        var tabs = panes.OrderBy(p => LocalId(p.Pane.Id) == "canvas" ? 0 : 1).ThenBy(p => Array.IndexOf(order, p.Place)).Select(p => new { id = p.Pane.Id, key = p.Pane.Id, title = p.Pane.LocalTitle }).ToList();
        return new
        {
            version = 1,
            root = tabs.Count == 0 ? null : new { type = "group", weight = 1, activeId = tabs[0].id, tabsAtBottom = true, panels = tabs },
            left = Array.Empty<object>(),
            right = Array.Empty<object>(),
        };
    }

    /// <summary>
    /// The workspace's first layout for MudDock: the start panes, the documents over the bottom panes, and the end panes in
    /// one row; the folded panes (○) on the side strips. One dock level.
    /// </summary>
    public static object DefaultLayout(IReadOnlyList<PlacedPane> panes)
    {
        // The Writer's task rail and "Ready to send" checklist are the tab their group opens on (S7 W1), whatever its place in the catalog order.
        object Group(IEnumerable<PlacedPane> items, double weight)
        {
            var ordered = items.OrderBy(p => LocalId(p.Pane.Id) is WriterPanes.TaskRail or WriterPanes.Checklist ? 0 : 1).ToList();
            return new
            {
                type = "group", weight, activeId = ordered.Count > 0 ? ordered[0].Pane.Id : null,
                panels = ordered.Select(p => new { id = p.Pane.Id, key = p.Pane.Id, title = p.Pane.LocalTitle }).ToList()
            };
        }

        List<PlacedPane> At(PanePlace place) => [.. panes.Where(p => p.Place == place)];
        var left = At(PanePlace.Left);
        var right = At(PanePlace.Right);
        var rightLower = At(PanePlace.RightLower);
        var bottom = At(PanePlace.Bottom);
        var documents = At(PanePlace.Document);
        var stripLeft = At(PanePlace.StripLeft);
        var stripRight = At(PanePlace.StripRight);

        var centre = new List<object>();
        if (documents.Count > 0) centre.Add(Group(documents, 3));
        if (bottom.Count > 0) centre.Add(Group(bottom, 1));

        var row = new List<object>();
        if (left.Count > 0) row.Add(Group(left, 1));
        if (centre.Count > 0) row.Add(new { type = "split", direction = "column", weight = 3.2, children = centre });
        if (right.Count > 0 && rightLower.Count > 0)
            row.Add(new { type = "split", direction = "column", weight = 1.2, children = new object[] { Group(right, 3), Group(rightLower, 2) } });
        else if (right.Count > 0 || rightLower.Count > 0) row.Add(Group([.. right, .. rightLower], 1.2));

        return new
        {
            version = 1,
            root = row.Count == 0 ? null : new { type = "split", direction = "row", weight = 1, children = row },
            left = stripLeft.Count == 0 ? Array.Empty<object>() : [Group(stripLeft, 1)],
            right = stripRight.Count == 0 ? Array.Empty<object>() : [Group(stripRight, 1)],
        };
    }
}
