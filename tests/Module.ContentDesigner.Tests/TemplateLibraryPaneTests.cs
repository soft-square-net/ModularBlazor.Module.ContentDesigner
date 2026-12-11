using System.Globalization;
using System.Net;
using System.Text;
using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.Lookups;
using soft.square.net.ModularBlazor.Abstractions.MudTail;
using soft.square.net.ModularBlazor.Abstractions.Preferences;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Module.ContentDesigner.Dialogs;
using soft.square.net.Module.ContentDesigner.Panels;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// Template library L3, the Templates pane «القوالب»: its scope follows the selection, its chips become LookupFilters
/// (and are remembered per user), the ghost preview never touches undo, applying is one undo step (this view or every
/// view, from the buttons or Enter / Shift+Enter), the keys are mirrored right to left, and the save buttons show only when
/// their dialog is available. Lists come from a fake ILookupService and actions go through a fake IModuleDialogs: the
/// pane calls neither DynamicFields nor Content Designer itself.
/// </summary>
public sealed class TemplateLibraryPaneTests : BunitContext
{
    private const int PostId = 41;
    private const string Part = "content:img";
    private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;
    private readonly Lookups _lookups = new();
    private readonly Dialogs _dialogs = new();
    private readonly InMemoryUserPreferences _preferences = new();
    private readonly Api _api = new();
    private readonly StudioSession _session;

    public TemplateLibraryPaneTests()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("ar");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IHttpClientFactory>(_api);
        Services.AddSingleton<ILookupService>(_lookups);
        Services.AddSingleton<IModuleDialogs>(_dialogs);
        Services.AddSingleton<IUserPreferences>(_preferences);
        Services.AddSingleton<IPageContext>(new Context());
        Services.AddSingleton(sp => new MudTailRuntime(sp.GetRequiredService<Microsoft.JSInterop.IJSRuntime>()));
        var client = new ContentDesignerClient(_api.CreateClient(""));
        _session = new StudioSession(PostId, () => client, e => e.Message, (_, _) => ValueTask.CompletedTask)
        {
            Displays = new StudioDisplays(new Source())
        };
    }

    protected override ValueTask DisposeAsyncCore()
    {
        StudioSessions.Remove(_session);
        CultureInfo.CurrentUICulture = _culture;
        return base.DisposeAsyncCore();
    }

    private async Task<IRenderedComponent<TemplateLibraryPanel>> PaneAsync()
    {
        // Again here, in the test's own async flow: the constructor's setting does not always reach it, and the pane then
        // rendered in another test's culture (CI: the «قوالبي» chip never appeared).
        CultureInfo.CurrentUICulture = new CultureInfo("ar");
        (await _session.OpenAsync()).ShouldBeTrue(_session.Error);
        StudioSessions.Add(_session);
        return Render<TemplateLibraryPanel>(p => p.Add(w => w.Context,
            new ContributionContext("contentdesigner:templates", StudioKeys.Post, PostId.ToString(CultureInfo.InvariantCulture))));
    }

    private async Task<IRenderedComponent<TemplateLibraryPanel>> FieldPaneAsync()
    {
        var pane = await PaneAsync();
        await pane.InvokeAsync(() => _session.Select(Part));
        pane.WaitForAssertion(() => pane.FindAll("[role=option]").Count.ShouldBe(3));
        return pane;
    }

    private static IElement Card(IRenderedComponent<TemplateLibraryPanel> pane, string key) =>
        pane.FindAll("[role=option]").Single(o => o.GetAttribute("data-card-id") == "block.image/" + key);

    private string? DisplayIn(string view) => DesignEditor.FindPlacement(_session.Views![view], Part)!.Display;

    // ───────────── scope ─────────────

    [Fact]
    public async Task With_nothing_selected_it_lists_the_post_templates_and_a_content_switches_it_to_its_field()
    {
        var pane = await PaneAsync();

        pane.WaitForAssertion(() => pane.FindAll("[role=option]").Count.ShouldBe(2));
        pane.Find(".cd-tpl").GetAttribute("dir").ShouldBe("rtl");
        var (key, query) = _lookups.Searches.Last(s => s.Key == TemplateLibrary.TemplatesLookup);
        query.Parent.ShouldBe("post.news");
        query.Take.ShouldBe(20);
        pane.Markup.ShouldContain("قوالب المنشورات");
        pane.Find(".cd-tpl__crumbs [aria-current]").TextContent.ShouldBe("المنشور");
        pane.Find(".cd-tpl__count").TextContent.ShouldBe("قالبان"); // Arabic dual

        await pane.InvokeAsync(() => _session.Select(Part));

        pane.WaitForAssertion(() => pane.FindAll("[role=option]").Count.ShouldBe(3));
        var field = _lookups.Searches.Last(s => s.Key == DisplayLibrary.DisplaysLookup).Query;
        field.Filters.ShouldNotBeNull().ShouldContain(new LookupFilter("Field", "eq", "block.image"));
        var crumbs = pane.FindAll(".cd-tpl__crumbs li");
        crumbs.Count.ShouldBe(3); // المنشور › region › field
        crumbs[0].TextContent.Trim().ShouldBe("المنشور");

        pane.FindAll(".cd-tpl__crumbs button")[0].Click(); // up to the post

        _session.Selected.ShouldBeNull();
        pane.WaitForAssertion(() => pane.FindAll("[role=option]").Count.ShouldBe(2));
    }

    // ───────────── filters ─────────────

    /// <summary>
    /// Finds the chip and clicks it in one retried step: the chips render again as lists and tags load, so a chip found
    /// by one render may be gone by the next (this flaked in CI with "Sequence contains no matching element").
    /// </summary>
    private static void ClickChip(IRenderedComponent<TemplateLibraryPanel> pane, string text) =>
        pane.WaitForAssertion(() => pane.FindAll(".cd-tpl__chips button").Single(b => b.TextContent == text).Click());

    [Fact]
    public async Task The_chips_are_sent_as_lookup_filters_and_remembered()
    {
        var pane = await FieldPaneAsync();

        ClickChip(pane, "قوالبي");
        pane.WaitForAssertion(() => _lookups.Searches.Last().Query.Filters!.ShouldContain(new LookupFilter("Origin", "eq", "mine")));
        ClickChip(pane, "جاهز لـ AMP");
        pane.WaitForAssertion(() => _lookups.Searches.Last().Query.Filters!.ShouldContain(new LookupFilter("AmpReady", "eq", "true")));
        // Tag chips arrive from an async lookup.
        ClickChip(pane, "مقال-طويل");

        pane.WaitForAssertion(() => _lookups.Searches.Last().Query.Filters.ShouldBe([
            new LookupFilter("Field", "eq", "block.image"), new LookupFilter("Origin", "eq", "mine"),
            new LookupFilter("AmpReady", "eq", "true"), new LookupFilter("Tags", "contains", "|مقال-طويل|")]));
        // Tag chips come from DynamicFields' tags lookup.
        _lookups.Searches.ShouldContain(s => s.Key == DisplayLibrary.TagsLookup);
        // Remembered for the user, and a new pane starts with them.
        var saved = await _preferences.GetAsync<LibraryFilters>(LibraryFilters.PreferencesModule, LibraryFilters.PreferencesKey);
        saved.ShouldNotBeNull().Origin.ShouldBe("mine");
        saved.AmpReady.ShouldBeTrue();
        saved.Tags.ShouldBe(["مقال-طويل"]);
    }

    [Fact]
    public void Filters_map_to_lookup_filters_per_scope_and_view()
    {
        var field = new LibraryScope(LibraryScopeKind.Field, "post.news", Part, "img", "block.image");
        var post = new LibraryScope(LibraryScopeKind.Post, "post.news");
        var filters = new LibraryFilters { Origin = "starter", ForView = true, Tags = ["photo"] };

        filters.ToLookupFilters(field, Views.Desktop).ShouldBe([
            new LookupFilter("Field", "eq", "block.image"), new LookupFilter("Origin", "eq", "starter"),
            new LookupFilter("Views", "contains", "|desktop|"), new LookupFilter("Tags", "contains", "|photo|")]);
        // In the AMP view "fits this view" means ready for AMP.
        filters.ToLookupFilters(field, Views.Amp).ShouldContain(new LookupFilter("AmpReady", "eq", "true"));
        // Post templates have no views or AMP filter, and no field.
        // Nor the field templates' tags: post templates have tag chips of their own.
        filters.ToLookupFilters(post, Views.Desktop).ShouldBe([new LookupFilter("Origin", "eq", "starter")]);
        (filters with { PostTags = ["تحقيق"] }).ToLookupFilters(post, Views.Desktop)
            .ShouldBe([new LookupFilter("Origin", "eq", "starter"), new LookupFilter("Tags", "contains", "|تحقيق|")]);
        new LibraryFilters().ToLookupFilters(post, Views.Mobile).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_content_inside_another_lists_its_templates_to_look_at_with_no_apply_ghost_or_save()
    {
        var pane = await PaneAsync();
        await pane.InvokeAsync(() => _session.Select("content:inner"));
        pane.WaitForAssertion(() => pane.FindAll("[role=option]").Count.ShouldBe(3));
        var undo = _session.CanUndo;

        pane.Find(".cd-tpl__notice[role=note] button").ShouldNotBeNull(); // «داخل …» with «حدّد …»
        pane.FindAll(".cd-tpl__crumbs button").Select(b => b.TextContent).Count().ShouldBe(2); // المنشور › the holder
        pane.FindAll("[role=option]")[0].MouseEnter();
        _session.Ghost.ShouldBeNull();
        pane.FindAll("[role=option]")[0].Click();
        pane.FindAll(".cd-tpl__actions").ShouldBeEmpty();
        pane.Find("[role=listbox]").KeyDown(new KeyboardEventArgs { Key = "Enter" });
        _session.CanUndo.ShouldBe(undo);
        pane.FindAll(".cd-tpl__save button").ShouldBeEmpty();

        // «حدّد …» moves to the holder, whose templates apply.
        pane.Find(".cd-tpl__notice button").Click();
        _session.Selected.ShouldBe(Part);
    }

    [Fact]
    public async Task A_content_with_no_place_of_its_own_in_the_view_takes_no_template_there()
    {
        var pane = await FieldPaneAsync();
        // The AMP view does not place the image: there it shows in the body, in reading order.
        await pane.InvokeAsync(() => _session.SelectView(Views.Amp));
        pane.WaitForAssertion(() => pane.Find(".cd-tpl__notice[role=note]").ShouldNotBeNull());

        pane.FindAll("[role=option]")[0].Click();
        pane.FindAll(".cd-tpl__actions").ShouldBeEmpty();
        _session.Ghost.ShouldBeNull();
        pane.FindAll(".cd-tpl__save button").ShouldBeEmpty();

        // Back in a view that places it, the template applies again.
        await pane.InvokeAsync(() => _session.SelectView(Views.Mobile));
        pane.WaitForAssertion(() => pane.FindAll(".cd-tpl__notice").ShouldBeEmpty());
        pane.FindAll("[role=option]")[0].Click();
        pane.FindAll(".cd-tpl__actions button").Count.ShouldBe(2);
    }

    [Fact]
    public void The_counter_counts_in_arabic_with_arabic_indic_digits()
    {
        TemplateLibraryPanel.TemplateCount(0, more: false).ShouldBe("لا قوالب");
        TemplateLibraryPanel.TemplateCount(1, more: false).ShouldBe("قالب واحد");
        TemplateLibraryPanel.TemplateCount(2, more: false).ShouldBe("قالبان");
        TemplateLibraryPanel.TemplateCount(3, more: false).ShouldBe("٣ قوالب");
        TemplateLibraryPanel.TemplateCount(12, more: false).ShouldBe("١٢ قالبًا");
        TemplateLibraryPanel.TemplateCount(100, more: false).ShouldBe("١٠٠ قالب");
        TemplateLibraryPanel.TemplateCount(20, more: true).ShouldBe("٢٠+ قالبًا");
    }

    [Fact]
    public void The_dry_run_counts_a_views_changes_in_arabic()
    {
        ApplyPostTemplateWindow.ChangeCount(1).ShouldBe("تغيير واحد");
        ApplyPostTemplateWindow.ChangeCount(2).ShouldBe("تغييران");
        ApplyPostTemplateWindow.ChangeCount(4).ShouldBe("٤ تغييرات");
        ApplyPostTemplateWindow.ChangeCount(15).ShouldBe("١٥ تغييرًا");
        ApplyPostTemplateWindow.ChangeCount(200).ShouldBe("٢٠٠ تغيير");
    }

    [Fact]
    public void A_tag_chip_toggles_in_its_own_scope_only()
    {
        var field = new LibraryScope(LibraryScopeKind.Field, "post.news", Part, "img", "block.image");
        var post = new LibraryScope(LibraryScopeKind.Post, "post.news");

        var filters = new LibraryFilters().WithTag("photo", field).WithTag("تحقيق", post);

        filters.Tags.ShouldBe(["photo"]);
        filters.PostTags.ShouldBe(["تحقيق"]);
        filters.WithTag("photo", field).Tags.ShouldBeEmpty();
        filters.WithTag("photo", field).PostTags.ShouldBe(["تحقيق"]);
    }

    [Fact]
    public async Task The_search_box_uses_the_lookup_search_and_highlights_with_arabic_folding()
    {
        var pane = await FieldPaneAsync();

        pane.Find(".cd-tpl__search").Input("صوره");

        pane.WaitForAssertion(() => _lookups.Searches.Last().Query.Q.ShouldBe("صوره"), TimeSpan.FromSeconds(3));
        // «صورة» in a title matches «صوره» (ة/ه folded), and is marked.
        pane.WaitForAssertion(() => pane.Find(".cd-tpl__match").TextContent.ShouldBe("صورة"));
    }

    // ───────────── ghost ─────────────

    [Fact]
    public async Task Hovering_a_card_shows_a_ghost_that_never_touches_undo()
    {
        var pane = await FieldPaneAsync();
        // The cards' live previews: the content through each display (drawn lazily, four per render).
        pane.FindAll(".cd-tpl__stage").ShouldBeEmpty(); // nothing drawn before the browser says the cards are in view
        await pane.Instance.OnCardsVisible(["block.image/default", "block.image/side-by-side", "block.image/cover"]);
        pane.WaitForAssertion(() => pane.FindAll(".cd-tpl__stage [data-cd-display]").Select(d => d.GetAttribute("data-cd-display"))
            .ShouldBe(["default", "side-by-side", "cover"], ignoreOrder: true));

        Card(pane, "side-by-side").TriggerEvent("onmouseenter", new MouseEventArgs());

        _session.Ghost.ShouldBe(new GhostDisplay(Part, "side-by-side"));
        _session.CanUndo.ShouldBeFalse();
        _session.Dirty.ShouldBeFalse();
        DisplayIn(Views.Mobile).ShouldBeNull(); // the design is untouched

        Card(pane, "side-by-side").TriggerEvent("onmouseleave", new MouseEventArgs());
        _session.Ghost.ShouldBeNull();

        // Keyboard focus shows it too; Esc clears it.
        var list = pane.Find("[role=listbox]");
        list.Focus();
        _session.Ghost.ShouldNotBeNull();
        list.KeyDown(new KeyboardEventArgs { Key = "Escape" });
        _session.Ghost.ShouldBeNull();
        _session.CanUndo.ShouldBeFalse();
    }

    // ───────────── apply ─────────────

    [Fact]
    public async Task All_views_applies_where_the_content_is_placed_as_one_undo_step()
    {
        var pane = await FieldPaneAsync();
        Card(pane, "side-by-side").Click();

        pane.FindAll(".cd-tpl__actions button").Single(b => b.TextContent == "كل العروض").Click();

        DisplayIn(Views.Mobile).ShouldBe("side-by-side");
        DisplayIn(Views.Desktop).ShouldBe("side-by-side");
        _session.Ghost.ShouldBeNull(); // apply clears the ghost

        _session.Undo();

        DisplayIn(Views.Mobile).ShouldBeNull();
        DisplayIn(Views.Desktop).ShouldBeNull();
        _session.CanUndo.ShouldBeFalse(); // it was one step
    }

    [Fact]
    public async Task Enter_applies_to_this_view_Shift_Enter_to_every_view_and_arrows_are_mirrored_right_to_left()
    {
        var pane = await FieldPaneAsync();
        var list = pane.Find("[role=listbox]");
        list.Focus(); // the first card is active

        list.KeyDown(new KeyboardEventArgs { Key = "ArrowLeft" }); // right to left: ← goes forward
        pane.Find("[role=listbox]").GetAttribute("aria-activedescendant").ShouldBe("cd-tpl-block-image-side-by-side");
        list.KeyDown(new KeyboardEventArgs { Key = "Enter" });

        DisplayIn(Views.Mobile).ShouldBe("side-by-side");
        DisplayIn(Views.Desktop).ShouldBeNull(); // this view only

        pane.Find("[role=listbox]").KeyDown(new KeyboardEventArgs { Key = "ArrowRight" }); // ← back to the first
        pane.Find("[role=listbox]").GetAttribute("aria-activedescendant").ShouldBe("cd-tpl-block-image-default");
        pane.Find("[role=listbox]").KeyDown(new KeyboardEventArgs { Key = "End" });
        pane.Find("[role=listbox]").KeyDown(new KeyboardEventArgs { Key = "Enter", ShiftKey = true });

        DisplayIn(Views.Mobile).ShouldBe("cover");
        DisplayIn(Views.Desktop).ShouldBe("cover");
        _session.Undo();
        DisplayIn(Views.Mobile).ShouldBe("side-by-side");
        DisplayIn(Views.Desktop).ShouldBeNull();
    }

    [Fact]
    public async Task Each_card_is_named_by_its_title_origin_and_views()
    {
        var pane = await FieldPaneAsync();

        var card = Card(pane, "side-by-side");
        card.GetAttribute("aria-label").ShouldBe("جنبًا إلى جنب مع صورة، المؤسسة، الجوال، سطح المكتب، AMP");
        Card(pane, "default").GetAttribute("aria-label").ShouldBe("الافتراضي، الأساسية، كل عروض الويب");
    }

    [Fact]
    public async Task A_post_template_opens_the_apply_window_built_from_the_dry_run()
    {
        _dialogs.Available.Add(TemplateLibrary.ApplyDialog);
        var pane = await PaneAsync();
        pane.WaitForAssertion(() => pane.FindAll("[role=option]").Count.ShouldBe(2));
        pane.FindAll("[role=option]")[0].Click();

        pane.FindAll(".cd-tpl__actions button").Single(b => b.TextContent == "طبّق…").Click();

        pane.WaitForAssertion(() => _dialogs.Shown.ShouldHaveSingleItem());
        var (id, parameters) = _dialogs.Shown[0];
        id.ShouldBe(TemplateLibrary.ApplyDialog);
        var apply = parameters.ShouldBeOfType<ApplyParameters>();
        apply.PostId.ShouldBe(PostId);
        apply.TemplateId.ShouldBe(4);
        apply.Version.ShouldBe(1);
        apply.ApplyOnConfirm.ShouldBeFalse(); // the studio applies through its own session: one undo step
    }

    // ───────────── save ─────────────

    [Fact]
    public async Task The_save_button_shows_only_when_DynamicFields_dialog_is_available()
    {
        var pane = await FieldPaneAsync();
        pane.FindAll(".cd-tpl__save button").ShouldBeEmpty();

        _dialogs.Available.Add(DisplayLibrary.SaveDraftDialog);
        pane.Render();

        pane.Find(".cd-tpl__save button").TextContent.ShouldBe("احفظ الشكل الحالي قالبًا…");
    }

    [Fact]
    public async Task A_reader_sees_no_apply_or_save_in_the_pane()
    {
        // L4: a writer with contentdesigner.read only saw "Save this post's design as template" (disabled).
        _api.CanArrange = false;
        _dialogs.Available.Add(TemplateLibrary.SaveDialog);
        _dialogs.Available.Add(DisplayLibrary.SaveDraftDialog);
        var pane = await PaneAsync();
        // Found and clicked in one retried step: the list renders again as the tags load.
        pane.WaitForAssertion(() => pane.FindAll("[role=option]")[0].Click());

        pane.FindAll(".cd-tpl__save button").ShouldBeEmpty();
        pane.FindAll(".cd-tpl__actions").ShouldBeEmpty();
    }

    [Fact]
    public async Task The_post_save_needs_the_right_to_manage_templates()
    {
        var permissions = new Permissions();
        Services.AddSingleton<IUserPermissions>(permissions);
        _dialogs.Available.Add(TemplateLibrary.SaveDialog);
        var pane = await PaneAsync();
        pane.Find(".cd-tpl__save button").ShouldNotBeNull();

        permissions.Held.Remove(TemplateLibrary.TemplatesPermission);
        pane.Render();

        pane.FindAll(".cd-tpl__save button").ShouldBeEmpty();
    }

    [Fact]
    public async Task Saving_the_post_as_template_lists_the_templates_and_their_tags_again()
    {
        _dialogs.Available.Add(TemplateLibrary.SaveDialog);
        _dialogs.Answer = DialogResult.Ok(new { id = 9 });
        var pane = await PaneAsync();
        int Asked(string key) => _lookups.Searches.Count(s => s.Key == key);
        var lists = Asked(TemplateLibrary.TemplatesLookup);
        var tags = _lookups.Searches.Count(s => s.Key != TemplateLibrary.TemplatesLookup);

        pane.Find(".cd-tpl__save button").Click();

        // L4: the list kept its old cards and tags until a reload.
        pane.WaitForAssertion(() => Asked(TemplateLibrary.TemplatesLookup).ShouldBe(lists + 1));
        _lookups.Searches.Count(s => s.Key != TemplateLibrary.TemplatesLookup).ShouldBeGreaterThan(tags);
    }

    [Fact]
    public async Task Saving_the_look_goes_through_DynamicFields_dialog_and_applies_the_new_key_as_one_step()
    {
        _dialogs.Available.Add(DisplayLibrary.SaveDraftDialog);
        _dialogs.Answer = DialogResult.Ok(new { field = "block.image", key = "my-look", id = "block.image/my-look", published = false });
        var pane = await FieldPaneAsync();
        pane.WaitForAssertion(() => _session.CurrentLook(Part).ShouldNotBeNull());

        pane.Find(".cd-tpl__save button").Click();

        pane.WaitForAssertion(() => DisplayIn(Views.Mobile).ShouldBe("my-look"));
        DisplayIn(Views.Desktop).ShouldBe("my-look");
        var (id, parameters) = _dialogs.Shown.ShouldHaveSingleItem();
        id.ShouldBe(DisplayLibrary.SaveDraftDialog);
        var sent = DialogResult.ToJson(parameters)!.Value;
        sent.GetProperty("field").GetString().ShouldBe("block.image");
        sent.GetProperty("trees").GetProperty("default").GetProperty("kind").GetString().ShouldBe("stack");
        sent.GetProperty("title").GetProperty("ar").GetString().ShouldNotBeNullOrEmpty();
        sent.GetProperty("dir").GetString().ShouldBe("rtl");
        _session.Undo();
        DisplayIn(Views.Mobile).ShouldBeNull();
        _session.CanUndo.ShouldBeFalse();
        // The studio never called DynamicFields itself.
        _api.Asked.ShouldNotContain(u => u.Contains("dynamicfields", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_properties_row_picks_through_the_display_picker_when_the_pane_is_closed()
    {
        (await _session.OpenAsync()).ShouldBeTrue(_session.Error);
        _dialogs.Available.Add(DisplayLibrary.PickDialog);
        _dialogs.Answer = DialogResult.Ok(new PickerResult(["block.image/cover"], [new PickedItem("block.image/cover", "غلاف")]));

        (await _session.PickDisplayAsync(_dialogs, Part)).ShouldBeTrue();

        var picker = _dialogs.Shown.ShouldHaveSingleItem().Parameters.ShouldBeOfType<PickerParameters>();
        picker.Values.ShouldBe(["block.image"]);
        picker.Selected.ShouldBe(["block.image/default"]);
        DisplayIn(Views.Mobile).ShouldBe("cover");
        DisplayIn(Views.Desktop).ShouldBeNull(); // this view only
    }

    // ───────────── the pieces ─────────────

    [Fact]
    public void A_saved_layout_gets_the_pane_beside_Contents_without_a_new_key()
    {
        const string saved = """
            {"version":1,"root":{"type":"split","direction":"row","children":[
              {"type":"group","weight":1,"panels":[{"key":"m:structure","title":"Structure"},{"key":"m:contents","title":"Contents"}]},
              {"type":"group","weight":3,"panels":[{"key":"m:designer","title":"Designer"}]}]},"left":[],"right":[]}
            """;

        var merged = DockLayouts.AddMissing(saved, "m:templates", "القوالب", "m:contents").ShouldNotBeNull();

        var group = System.Text.Json.Nodes.JsonNode.Parse(merged)!["root"]!["children"]![0]!["panels"]!.AsArray();
        group.Select(p => (string)p!["key"]!).ShouldBe(["m:templates", "m:structure", "m:contents"]);
        DockLayouts.AddMissing(merged, "m:templates", "القوالب", "m:contents").ShouldBeNull(); // there already
        // On an auto-hide strip counts as there: the user put it there.
        DockLayouts.AddMissing("""{"root":{"type":"group","panels":[]},"left":[{"key":"m:templates"}]}""", "m:templates", "x", null).ShouldBeNull();
        DockLayouts.AddMissing("not json", "m:templates", "x", null).ShouldBeNull();
    }

    [Fact]
    public void Previews_draw_four_at_a_time_and_only_once_seen()
    {
        var lazy = new LazyPreviews();
        foreach (var id in Enumerable.Range(1, 6).Select(i => "c" + i)) lazy.Seen(id).ShouldBeTrue();
        lazy.Seen("c1").ShouldBeFalse();

        lazy.Release().ShouldBeTrue();
        lazy.Drawn("c4").ShouldBeTrue();
        lazy.Drawn("c5").ShouldBeFalse();
        lazy.Release().ShouldBeTrue();
        lazy.Drawn("c6").ShouldBeTrue();
        lazy.Release().ShouldBeFalse();
        lazy.Drawn("c9").ShouldBeFalse(); // never seen: never drawn
    }

    [Fact]
    public void Numbers_use_Arabic_Indic_digits_in_the_Arabic_UI()
    {
        StudioDigits.Of(12).ShouldBe("١٢");
        StudioDigits.Of("20+").ShouldBe("٢٠+");
        CultureInfo.CurrentUICulture = new CultureInfo("en");
        StudioDigits.Of(12).ShouldBe("12");
    }

    [Fact]
    public async Task The_pane_says_it_is_open_while_it_is_in_the_dock()
    {
        var pane = await PaneAsync();
        _session.TemplatesPaneOpen.ShouldBeTrue();
        var wanted = 0;
        _session.TemplatesWanted += () => wanted++;

        _session.ShowTemplates(Part);

        wanted.ShouldBe(1);
        _session.Selected.ShouldBe(Part);
        await pane.InvokeAsync(pane.Instance.Dispose); // the dock closed it
        _session.TemplatesPaneOpen.ShouldBeFalse();
    }

    // ───────────── fakes ─────────────

    private sealed class Lookups : ILookupService
    {
        public List<(string Key, LookupQuery Query)> Searches { get; } = [];

        private static LookupItem Display(string key, string title, string origin, string views, bool amp, string? tags = null) =>
            new("block.image/" + key, title)
            {
                Extra = new Dictionary<string, string?>
                {
                    ["Key"] = key, ["Field"] = "block.image", ["Origin"] = origin, ["Views"] = views, ["AmpReady"] = amp ? "true" : "false",
                    ["Tags"] = tags, ["Published"] = "true"
                }
            };

        private static readonly LookupItem[] Displays =
        [
            Display("default", "الافتراضي", "starter", "|default|", false),
            Display("side-by-side", "جنبًا إلى جنب مع صورة", "tenant", "|mobile|desktop|", true, "|مقال-طويل|"),
            Display("cover", "غلاف والعنوان فوق الصورة", "mine", "|default|amp|", true),
        ];

        private static readonly LookupItem[] Templates =
        [
            new("4", "قراءة طويلة") { Extra = new Dictionary<string, string?> { ["Kind"] = "post.news", ["Origin"] = "tenant", ["Tags"] = "|تحقيق|" } },
            new("5", "خبر عاجل") { Extra = new Dictionary<string, string?> { ["Kind"] = "post.news", ["Origin"] = "starter", ["IsDefault"] = "true" } },
        ];

        public Task<IReadOnlyList<LookupDescriptor>> CatalogAsync(bool refresh = false, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<LookupDescriptor>>([]);
        public Task<LookupDescriptor?> FindAsync(string key, CancellationToken ct = default) => Task.FromResult<LookupDescriptor?>(null);

        public Task<IReadOnlyList<LookupItem>> ResolveAsync(string key, IReadOnlyCollection<string> keys, IReadOnlyList<LookupFilter>? filters = null, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<LookupItem>>([.. Displays.Where(d => keys.Contains(d.Key))]);

        public Task<LookupPage> SearchAsync(string key, LookupQuery query, CancellationToken ct = default)
        {
            lock (Searches) Searches.Add((key, query));
            IReadOnlyList<LookupItem> items = key switch
            {
                DisplayLibrary.DisplaysLookup => [.. Displays.Where(d => query.Q is null || soft.square.net.ModularBlazor.Abstractions.Localization.ArabicFold.Contains(d.Text, query.Q))],
                TemplateLibrary.TemplatesLookup => Templates,
                DisplayLibrary.TagsLookup => [new LookupItem("مقال-طويل", "مقال-طويل")],
                TemplateLibrary.TagsLookup => [new LookupItem("تحقيق", "تحقيق")],
                _ => []
            };
            return Task.FromResult(new LookupPage(items, false, query.IncludeTotal ? items.Count : null));
        }
    }

    private sealed class Dialogs : IModuleDialogs
    {
        public HashSet<string> Available { get; } = [];
        public List<(string Id, object? Parameters)> Shown { get; } = [];
        public DialogResult Answer { get; set; } = DialogResult.Cancel();

        public Task<DialogResult> ShowAsync(string dialogId, object? parameters = null, DialogOptions? options = null, CancellationToken cancellationToken = default)
        {
            Shown.Add((dialogId, parameters));
            return Task.FromResult(Answer);
        }

        public bool IsAvailable(string dialogId) => Available.Contains(dialogId);
    }

    /// <summary>DynamicFields' displays of block.image, as the rendering package's catalog loads them.</summary>
    private sealed class Source : IRenderCatalogSource
    {
        public Task<RenderField?> FieldAsync(string key, int version, CancellationToken ct = default) =>
            Task.FromResult<RenderField?>(new RenderField(key, version, key, "ImageObject", []));

        public Task<IReadOnlyList<DisplayResolution>> ResolveAsync(IReadOnlyList<DisplayRequest> requests, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<DisplayResolution>>([.. requests.Select(r => new DisplayResolution(r.Field, r.Version, r.Display, true,
                [new ResolvedDisplay(r.Display, 1, null, null, new DisplayTrees(new DisplayNode { Kind = "stack" }))]))]);
    }

    private sealed class Context : IPageContext
    {
        public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();
        public string? Get(string key) => null;
        public void Set(string key, string value) { }
        public void Clear(string key) { }
#pragma warning disable CS0067
        public event Action? Changed;
#pragma warning restore CS0067
    }

    private sealed class Permissions : IUserPermissions
    {
        public HashSet<string> Held { get; } = [TemplateLibrary.ReadPermission, TemplateLibrary.ArrangePermission, TemplateLibrary.TemplatesPermission];
        public bool IsLoaded => true;
        public bool Has(string permission) => Held.Contains(permission);
        public bool HasAny(IEnumerable<string> permissions) => permissions.Any(Held.Contains);
#pragma warning disable CS0067
        public event Action? Changed;
#pragma warning restore CS0067
    }

    /// <summary>The gateway: Content Designer's API for the opened post (rights to arrange it); nothing else answers.</summary>
    private sealed class Api : HttpMessageHandler, IHttpClientFactory
    {
        public List<string> Asked { get; } = [];
        public bool CanArrange { get; set; } = true;

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false) { BaseAddress = new Uri("http://gateway.localhost/") };

        private object Workspace() => new
        {
            post = new { id = PostId, publicId = "pub-41", title = "الخبر", kind = "post.news", kindVersion = 1, version = 1 },
            contents = new[]
            {
                new { contentId = "img", nodeId = "n-2", fieldKey = "block.image", fieldVersion = 1, stage = "draft" },
                new { contentId = "inner", nodeId = "n-3", fieldKey = "block.image", fieldVersion = 1, stage = "draft" }
            },
            document = new
            {
                kind = "post.news", title = "الخبر", culture = "ar", direction = "rtl", root = new { headline = "الخبر" },
                // "inner" is a content inside "img" (as a paragraph sits in the body): it is laid out with it.
                contents = new[]
                {
                    new
                    {
                        id = "img", nodeId = "n-2", fieldKey = "block.image", fieldVersion = 1, content = new { caption = "هيئة الميناء" }, style = new { },
                        children = new[] { new { id = "inner", nodeId = "n-3", fieldKey = "block.image", fieldVersion = 1, content = new { caption = "داخلية" }, style = new { } } }
                    }
                }
            },
            kindValues = Array.Empty<object>(),
            fieldStyles = new Dictionary<string, object>(),
            design = new
            {
                postId = PostId, publicId = "pub-41", kind = "post.news", version = 1,
                // Mobile and Desktop have designs of their own; Tablet follows Mobile; AMP does not place the image.
                draft = StudioJson.ToApi(new DViews(
                    new DView([new DRegion("main", "Section")], [new DPlacement(Part, "main", 0)]),
                    DView.Inherit(Views.Mobile),
                    new DView([new DRegion("main", "Section")], [new DPlacement(Part, "main", 0)]),
                    new DView([new DRegion("main", "Section")], [])))
            },
            rights = new { postId = PostId, canArrange = CanArrange, canPublish = CanArrange }
        };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            lock (Asked) Asked.Add(path);
            object answer = path.EndsWith("/workspace", StringComparison.Ordinal) ? Workspace()
                : path.EndsWith("/rights", StringComparison.Ordinal) ? new { postId = PostId, canArrange = CanArrange, canPublish = CanArrange }
                : path.EndsWith("/events", StringComparison.Ordinal) ? new { events = Array.Empty<object>(), last = 0, more = false }
                : Array.Empty<object>();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(answer, StudioJson.Options), Encoding.UTF8, "application/json")
            });
        }
    }
}
