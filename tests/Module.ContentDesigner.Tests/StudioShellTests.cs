using System.Text.Json;
using soft.square.net.ModularBlazor.Abstractions.Preferences;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Share.All;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// The new studio's shell (new studio layout plan, S3): the workspace picked from the user's grants, the panes a user may not
/// use left out (and not brought back by the merge on load), the per-workspace layout keys, Ctrl+K matching with Arabic
/// folding, and the toolbar's labels and folding.
/// </summary>
public class StudioShellTests
{
    private static readonly StudioGrants None = new(false, false, false, false, false);
    private static readonly StudioGrants Arranger = new(true, true, true, true, false); // arrange implies structure, views, source
    private static readonly StudioGrants Admin = new(true, true, true, true, true);

    // ───────────── workspace picking ─────────────

    [Theory]
    [InlineData(false, false, false, false, false, StudioWorkspaces.Writer)] // read only
    [InlineData(false, true, true, true, false, StudioWorkspaces.Designer)]
    [InlineData(true, false, false, true, false, StudioWorkspaces.Editor)] // arrange without structure and views
    [InlineData(true, true, false, true, false, StudioWorkspaces.Editor)] // structure alone is not Designer
    [InlineData(true, true, true, true, false, StudioWorkspaces.Designer)]
    [InlineData(true, true, true, true, true, StudioWorkspaces.Admin)]
    [InlineData(false, false, false, false, true, StudioWorkspaces.Admin)] // layouts.manage is enough
    public void The_highest_workspace_the_grants_allow(bool arrange, bool structure, bool views, bool source, bool manage, string expected) =>
        StudioWorkspaces.Highest(new(arrange, structure, views, source, manage)).ShouldBe(expected);

    [Fact]
    public void A_rights_answer_that_says_nothing_never_promotes_to_admin()
    {
        var grants = StudioGrants.Of(new PostRightsDto { PostId = 1, CanArrange = true });
        grants.ManageLayouts.ShouldBeFalse();
        grants.Structure.ShouldBeTrue(); // an older server leaves the commands on
        StudioWorkspaces.Highest(grants).ShouldBe(StudioWorkspaces.Designer);
        StudioWorkspaces.Highest(StudioGrants.Of(null)).ShouldBe(StudioWorkspaces.Writer);
        StudioWorkspaces.Highest(StudioGrants.Of(new PostRightsDto { PostId = 1, CanManageLayouts = true })).ShouldBe(StudioWorkspaces.Admin);
    }

    [Fact]
    public void A_user_may_pick_a_lower_workspace_but_never_a_higher_one()
    {
        StudioWorkspaces.Offered(Admin).ShouldBe([StudioWorkspaces.Admin, StudioWorkspaces.Designer, StudioWorkspaces.Editor, StudioWorkspaces.Writer]);
        StudioWorkspaces.Offered(Arranger).ShouldBe([StudioWorkspaces.Designer, StudioWorkspaces.Editor, StudioWorkspaces.Writer]);
        StudioWorkspaces.Offered(None).ShouldBe([StudioWorkspaces.Writer]);

        StudioWorkspaces.Pick(Admin, StudioWorkspaces.Editor).ShouldBe(StudioWorkspaces.Editor); // the remembered lower one
        StudioWorkspaces.Pick(Arranger, StudioWorkspaces.Admin).ShouldBe(StudioWorkspaces.Designer); // grants since lost: the highest now
        StudioWorkspaces.Pick(Admin, null).ShouldBe(StudioWorkspaces.Admin);
        StudioWorkspaces.Pick(Admin, "nonsense").ShouldBe(StudioWorkspaces.Admin);
    }

    [Fact]
    public void Alt_1_to_4_pick_writer_editor_designer_admin_when_offered()
    {
        StudioWorkspaces.ByShortcut(1, Admin).ShouldBe(StudioWorkspaces.Writer);
        StudioWorkspaces.ByShortcut(2, Admin).ShouldBe(StudioWorkspaces.Editor);
        StudioWorkspaces.ByShortcut(3, Admin).ShouldBe(StudioWorkspaces.Designer);
        StudioWorkspaces.ByShortcut(4, Admin).ShouldBe(StudioWorkspaces.Admin);
        StudioWorkspaces.ByShortcut(4, Arranger).ShouldBeNull(); // not offered
        StudioWorkspaces.ByShortcut(9, Admin).ShouldBeNull();
    }

    [Fact]
    public void Each_workspace_keeps_its_layout_under_its_own_key()
    {
        StudioLayoutStore.Key(StudioWorkspaces.Editor).ShouldBe("studio.layout/editor");
        StudioLayoutStore.Key(StudioWorkspaces.Designer).ShouldBe("studio.layout/designer");
        StudioLayoutStore.Key(StudioWorkspaces.Admin).ShouldBe("studio.layout/admin");
        StudioLayoutStore.Key(StudioWorkspaces.Writer).ShouldBe("studio.layout/writer");
        StudioWorkspaces.All.Select(StudioLayoutStore.Key).Distinct().Count().ShouldBe(4);
    }

    [Fact]
    public async Task A_layout_is_saved_under_the_workspace_it_changed_in_even_after_a_switch()
    {
        await using var store = new StudioLayoutStore(new InMemoryUserPreferences());
        store.Changed("""{"version":1,"root":null}""", StudioWorkspaces.Designer);
        await store.FlushAsync(); // what the page does before it leaves a workspace
        (await store.LoadAsync(StudioWorkspaces.Admin)).ShouldBeNull();
        (await store.LoadAsync(StudioWorkspaces.Editor)).ShouldBeNull();
        (await store.LoadAsync(StudioWorkspaces.Designer)).ShouldNotBeNull();
    }

    // ───────────── the panes of a workspace ─────────────

    private static ShellContribution Pane(string local, bool document = false, string? area = null) =>
        new("cd:" + local, ShellContributionKinds.DockPanel, local, "X") { ForStudio = StudioKeys.Studio, Document = document, Area = area ?? DockPanelAreas.Right };

    private static readonly ShellContribution[] Catalog =
    [
        Pane("designer", true), Pane("canvas", true), Pane("output", true), Pane("contents", area: DockPanelAreas.Left), Pane("structure", area: DockPanelAreas.Left),
        Pane("templates", area: DockPanelAreas.Left), Pane("explorer", area: DockPanelAreas.Left), Pane("properties"), Pane("toolbox"), Pane("problems", area: DockPanelAreas.Bottom),
        Pane("activity", area: DockPanelAreas.Bottom), Pane("workflow"), Pane("history"), Pane("jsonld"), Pane("formats"),
    ];

    private static List<string> Locals(IEnumerable<PlacedPane> panes, PanePlace? place = null) =>
        [.. panes.Where(p => place is null || p.Place == place).Select(p => StudioWorkspaces.LocalId(p.Pane.Id))];

    [Fact]
    public void There_is_one_dock_level_canvas_and_outputs_are_documents_and_the_nested_designer_is_gone()
    {
        var placed = StudioWorkspaces.Catalog(StudioWorkspaces.Designer, Catalog, Arranger);

        Locals(placed).ShouldNotContain("designer");
        Locals(placed, PanePlace.Document).ShouldBe(["canvas", "output"]);
        Locals(placed).ShouldContain("properties"); // an ordinary pane beside the others
        Locals(placed).ShouldContain("toolbox");
        Locals(placed).ShouldContain("structure");
    }

    [Fact]
    public void The_workbench_differs_by_workspace_as_the_plan_table_says()
    {
        var editor = StudioWorkspaces.Catalog(StudioWorkspaces.Editor, Catalog, Arranger);
        Locals(editor, PanePlace.Left).ShouldBe(["contents", "structure"]);
        Locals(editor, PanePlace.Document).ShouldBe(["canvas"]);
        Locals(editor, PanePlace.StripRight).ShouldBe(["toolbox"]); // available, folded
        Locals(editor).ShouldNotContain("output"); // not offered to editors
        Locals(editor).ShouldNotContain("jsonld");

        var designer = StudioWorkspaces.Catalog(StudioWorkspaces.Designer, Catalog, Arranger);
        Locals(designer, PanePlace.Bottom).ShouldBe(["problems", "jsonld", "formats"]);
        Locals(designer, PanePlace.StripLeft).ShouldBe(["contents"]);

        var admin = StudioWorkspaces.Catalog(StudioWorkspaces.Admin, Catalog, Admin);
        Locals(admin, PanePlace.Left).ShouldBe(["contents", "structure", "templates", "toolbox"], ignoreOrder: true); // catalog order
        Locals(admin, PanePlace.Bottom).ShouldContain("workflow");
    }

    [Fact]
    public void A_pane_the_user_may_not_use_is_hidden_not_shown_disabled()
    {
        var noStructure = Arranger with { Structure = false };
        Locals(StudioWorkspaces.Catalog(StudioWorkspaces.Admin, Catalog, noStructure)).ShouldNotContain("toolbox"); // Blocks needs structure

        var noSource = Arranger with { Source = false };
        var designer = Locals(StudioWorkspaces.Catalog(StudioWorkspaces.Designer, Catalog, noSource));
        designer.ShouldNotContain("output");
        designer.ShouldNotContain("jsonld");
        designer.ShouldNotContain("formats");
        designer.ShouldContain("canvas");
    }

    [Fact]
    public void Another_modules_pane_is_offered_where_it_asks_to_be()
    {
        var ai = Pane("ai");
        var other = new ShellContribution("elsa:status", ShellContributionKinds.DockPanel, "Status", "X") { ForStudio = StudioKeys.Studio, Area = DockPanelAreas.Bottom };
        var placed = StudioWorkspaces.Catalog(StudioWorkspaces.Designer, [.. Catalog, ai, other], Arranger);

        placed.Single(p => p.Pane.Id == "elsa:status").Place.ShouldBe(PanePlace.Bottom);
        placed.Single(p => p.Pane.Id == "cd:ai").Place.ShouldBe(PanePlace.Right); // design v1: a tab beside Properties
    }

    private static string SavedLayout(params string[] keys) => JsonSerializer.Serialize(new
    {
        version = 1,
        root = new { type = "group", panels = keys.Select(k => new { key = k, title = "t" }).ToArray() },
        left = Array.Empty<object>(), right = Array.Empty<object>()
    });

    [Fact]
    public void The_merge_on_load_does_not_bring_a_hidden_pane_back_and_drops_it_from_a_saved_layout()
    {
        // The user saved a layout while they could use Blocks (cd:toolbox); now they lost `structure`.
        var saved = SavedLayout("cd:canvas", "cd:properties", "cd:toolbox");
        var placed = StudioWorkspaces.Catalog(StudioWorkspaces.Designer, Catalog, Arranger with { Structure = false });

        var merged = DockLayouts.Merge(saved, StudioWorkspaces.MergeCatalog(placed));

        merged.Dropped.ShouldContain("cd:toolbox");
        merged.Added.ShouldNotContain("cd:toolbox");
        merged.Json!.ShouldNotContain("cd:toolbox");

        // And a layout that never had it does not get it.
        var again = DockLayouts.Merge(SavedLayout("cd:canvas"), StudioWorkspaces.MergeCatalog(placed));
        again.Added.ShouldNotContain("cd:toolbox");
        again.Json!.ShouldNotContain("cd:toolbox");
    }

    [Fact]
    public void The_default_layout_has_one_dock_with_strips_for_the_folded_panes()
    {
        var placed = StudioWorkspaces.Catalog(StudioWorkspaces.Editor, Catalog, Arranger);
        var json = JsonSerializer.Serialize(StudioWorkspaces.DefaultLayout(placed));

        json.ShouldContain("cd:canvas");
        json.ShouldNotContain("cd:designer");
        using var layout = JsonDocument.Parse(json);
        layout.RootElement.GetProperty("right").GetArrayLength().ShouldBe(1); // the folded Blocks palette
        layout.RootElement.GetProperty("left").GetArrayLength().ShouldBe(1); // the folded Templates
    }

    [Fact]
    public void The_admin_default_layout_gives_ad_slots_its_own_group_under_properties()
    {
        var panes = new[] { Pane("canvas", true), Pane("properties"), Pane("history"), Pane("ai"), Pane("adslots"), Pane("layouts") };
        var placed = StudioWorkspaces.Catalog(StudioWorkspaces.Admin, panes, Admin);

        placed.Single(p => StudioWorkspaces.LocalId(p.Pane.Id) == "adslots").Place.ShouldBe(PanePlace.RightLower);
        using var layout = JsonDocument.Parse(JsonSerializer.Serialize(StudioWorkspaces.DefaultLayout(placed)));
        var row = layout.RootElement.GetProperty("root").GetProperty("children");
        var end = row.EnumerateArray().Last();
        end.GetProperty("type").GetString().ShouldBe("split");
        end.GetProperty("direction").GetString().ShouldBe("column");
        var groups = end.GetProperty("children").EnumerateArray().Select(g => g.GetProperty("panels").EnumerateArray().Select(t => t.GetProperty("id").GetString()).ToArray()).ToArray();
        groups[0].ShouldContain("cd:properties");
        groups[0].ShouldNotContain("cd:adslots");
        groups[1].ShouldContain("cd:adslots");
    }

    [Fact]
    public void The_designer_keeps_ad_slots_beside_properties_in_one_group()
    {
        var placed = StudioWorkspaces.Catalog(StudioWorkspaces.Designer, [Pane("canvas", true), Pane("properties"), Pane("adslots")], Arranger);

        placed.Single(p => StudioWorkspaces.LocalId(p.Pane.Id) == "adslots").Place.ShouldBe(PanePlace.Right);
    }

    // ───────────── Ctrl+K ─────────────

    [Theory]
    [InlineData("إضافة", "اضافه")] // alef with hamza, taa marbuta
    [InlineData("اضافة", "اضافه")]
    [InlineData("المَحتوى", "المحتوي")] // diacritics, alef maqsura → yaa
    [InlineData("مــحـــتوى", "محتوي")] // tatweel
    [InlineData("آلة", "اله")]
    [InlineData("Save", "save")]
    [InlineData("المنشور ٢", "المنشور 2")] // Arabic-Indic digit
    [InlineData("۲", "2")] // extended digit
    public void Arabic_folding_ignores_diacritics_tatweel_forms_and_digit_scripts(string text, string folded) =>
        SearchFold.Fold(text).ShouldBe(folded);

    private static readonly SearchItem[] Items =
    [
        new("save", "حفظ", "نشر", "save", "Ctrl+S", "save"),
        new("publish", "نشر", "نشر", "send", null, "publish"),
        new("library", "إدراج من المكتبة", "إدراج", "library"),
        new("workspace:editor", "مساحة العمل: المحرّر", "مساحة العمل", null, "Alt+2", "editor"),
        new("pane:cd:problems", "المشكلات", "اللوحات", "circle-alert"),
        new("view:2", "العرض ٢", "العرض"),
        new("undo", "تراجع", "تحرير", "undo-2", "Ctrl+Z", null, "لا شيء للتراجع عنه"),
    ];

    [Fact]
    public void Search_finds_an_item_whatever_the_alef_taa_marbuta_diacritics_or_tatweel_typed()
    {
        CommandSearch.Match(Items, "ادراج").Select(i => i.Id).ShouldBe(["library"]);
        CommandSearch.Match(Items, "إدراج مكتبه").Select(i => i.Id).ShouldBe(["library"]);
        CommandSearch.Match(Items, "المُشكِلات").Select(i => i.Id).ShouldBe(["pane:cd:problems"]);
        CommandSearch.Match(Items, "مـكـتـبة").Select(i => i.Id).ShouldBe(["library"]);
        CommandSearch.Match(Items, "المحرر").Select(i => i.Id).ShouldBe(["workspace:editor"]);
    }

    [Fact]
    public void Arabic_indic_and_western_digits_are_equal_in_the_search()
    {
        CommandSearch.Match(Items, "2").Select(i => i.Id).ShouldBe(["view:2"]);
        CommandSearch.Match(Items, "٢").Select(i => i.Id).ShouldBe(["view:2"]);
        CommandSearch.Match(Items, "العرض 2").Select(i => i.Id).ShouldBe(["view:2"]);
    }

    [Fact]
    public void Search_finds_by_keywords_in_the_other_language_and_ranks_label_starts_first()
    {
        CommandSearch.Match(Items, "publish").Select(i => i.Id).ShouldBe(["publish"]);
        CommandSearch.Match(Items, "SAVE").Select(i => i.Id).ShouldBe(["save"]);
        // "نشر" is the label of Publish and the group of Save: the label hit comes first.
        CommandSearch.Match(Items, "نشر").Select(i => i.Id).ShouldBe(["publish", "save"]);
        CommandSearch.Match(Items, "  ").Count.ShouldBe(Items.Length); // nothing typed: everything
        CommandSearch.Match(Items, "لا يوجد هذا").ShouldBeEmpty();
    }

    [Fact]
    public void A_command_that_cannot_run_still_shows_with_its_reason()
    {
        var undo = CommandSearch.Match(Items, "تراجع").Single();
        undo.Enabled.ShouldBeFalse();
        undo.Why.ShouldBe("لا شيء للتراجع عنه");
    }

    [Fact]
    public void The_arrow_keys_move_through_the_results_and_wrap()
    {
        CommandSearch.Move(-1, 1, 3).ShouldBe(0);
        CommandSearch.Move(-1, -1, 3).ShouldBe(2);
        CommandSearch.Move(0, 1, 3).ShouldBe(1);
        CommandSearch.Move(2, 1, 3).ShouldBe(0);
        CommandSearch.Move(0, -1, 3).ShouldBe(2);
        CommandSearch.Move(0, 1, 0).ShouldBe(-1);
    }

    [Fact]
    public void A_tooltip_names_the_command_then_its_shortcut_then_why_it_is_off()
    {
        var command = new StudioCommand("undo", "edit", "undo-2", "تراجع", () => Task.CompletedTask, "Ctrl+Z", "لا شيء للتراجع عنه");
        command.Tip.ShouldBe("تراجع (Ctrl+Z): لا شيء للتراجع عنه");
        command.Tip.ShouldStartWith(command.Label); // the aria-label is the name the tooltip starts with
        new StudioCommand("x", "edit", "x", "حفظ", () => Task.CompletedTask).Tip.ShouldBe("حفظ");
    }

    // ───────────── the toolbar ─────────────

    private static readonly IReadOnlyList<ToolbarGroup> Groups =
    [
        new(ToolbarFolding.Navigate, 1, 180), new(ToolbarFolding.Edit, 3), new(ToolbarFolding.Insert, 1, 0, 1), new(ToolbarFolding.View, 1, 280),
        new(ToolbarFolding.Check, 3, 0, 1), new(ToolbarFolding.Publish, 4, 0, 2), new(ToolbarFolding.Window, 4, 0, 1),
    ];

    [Fact]
    public void Button_labels_show_from_1100_px_and_the_groups_names_from_1280()
    {
        ToolbarFolding.Fit(Groups, 1920).GroupLabels.ShouldBeTrue();
        ToolbarFolding.Fit(Groups, 1280).GroupLabels.ShouldBeTrue();
        ToolbarFolding.Fit(Groups, 1279).GroupLabels.ShouldBeFalse();
        ToolbarFolding.Fit(Groups, 1128).Labels.ShouldBeTrue(); // a 1440 px window beside the app's sidebar
        ToolbarFolding.Fit(Groups, 1099).Labels.ShouldBeFalse();
        ToolbarFolding.Fit(Groups, 1024).Labels.ShouldBeFalse();
    }

    [Fact]
    public void Each_group_of_the_built_in_layout_opens_on_the_pane_the_design_shows_first()
    {
        // The catalog lists Output before the canvas and Templates before the structure; the workspace's spec decides.
        var placed = StudioWorkspaces.Catalog(StudioWorkspaces.Designer, [.. Catalog.Reverse(), Pane("assistant")], Arranger);
        string FirstAt(PanePlace place) => StudioWorkspaces.LocalId(placed.First(p => p.Place == place).Pane.Id);

        FirstAt(PanePlace.Document).ShouldBe("canvas");
        FirstAt(PanePlace.Left).ShouldBe("structure");
        FirstAt(PanePlace.Right).ShouldBe("properties");
        placed.Single(p => p.Pane.Id == "cd:assistant").Place.ShouldBe(PanePlace.Right); // Module.Ai's pane, "ai" in the specs
    }

    [Fact]
    public void Everything_shows_when_it_fits()
    {
        var fit = ToolbarFolding.Fit(Groups, 1600);
        fit.Folded.ShouldBeEmpty();
        fit.Visible.ShouldBe(ToolbarFolding.Order);
    }

    [Fact]
    public void Groups_fold_from_the_end_window_first_then_check()
    {
        var narrow = ToolbarFolding.Fit(Groups, 900);
        narrow.Folded.ShouldNotBeEmpty();
        narrow.Folded[0].ShouldBe(ToolbarFolding.Window);
        narrow.Visible.ShouldContain(ToolbarFolding.Navigate); // the start of the bar never folds
        narrow.Visible.ShouldContain(ToolbarFolding.Publish);

        var narrower = ToolbarFolding.Fit(Groups, 820);
        narrower.Folded.Take(2).ShouldBe([ToolbarFolding.Window, ToolbarFolding.Check]);

        // Wider never folds more than narrower.
        var previous = int.MaxValue;
        foreach (var width in new[] { 600, 700, 800, 900, 1000, 1100, 1279, 1280, 1500 })
        {
            var folded = ToolbarFolding.Fit(Groups, width).Folded.Count;
            folded.ShouldBeLessThanOrEqualTo(previous == int.MaxValue ? folded : Math.Max(previous, folded));
            previous = Math.Min(previous, folded);
        }
    }
}
