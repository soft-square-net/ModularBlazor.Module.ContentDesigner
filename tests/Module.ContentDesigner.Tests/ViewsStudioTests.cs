using System.Globalization;
using System.Net;
using System.Reflection;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.MudTail;
using soft.square.net.Share.All;
using soft.square.net.Module.ContentDesigner.Dialogs;
using soft.square.net.Module.ContentDesigner.Panels;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// Independent views V4, the Studio: the view tabs show each view's mode (Linked to its base, or Own) and a dot when an
/// Own view's base changed; the tab menu's Fork and Link are each one undo step (Link of an Own view asks first); Re-sync
/// opens the registered window, which applies only the changes picked; «يطبَّق على» follows the edit rule (the view and
/// the views Linked to it). Arabic, right to left.
/// </summary>
public sealed class ViewsStudioTests : BunitContext
{
    private const int PostId = 9417;
    private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;
    private readonly Api _api = new();
    private readonly Dialogs _dialogs = new();
    private readonly StudioSession _session;

    public ViewsStudioTests()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("ar");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IHttpClientFactory>(_api);
        Services.AddSingleton<IModuleDialogs>(_dialogs);
        Services.AddSingleton(sp => new MudTailRuntime(sp.GetRequiredService<Microsoft.JSInterop.IJSRuntime>()));
        var client = new ContentDesignerClient(_api.CreateClient(""));
        _session = new StudioSession(PostId, () => client, e => e.Message, (_, _) => ValueTask.CompletedTask);
        _session.TakeDesign(Design(1, Sample()), clearHistory: true);
    }

    protected override ValueTask DisposeAsyncCore()
    {
        CultureInfo.CurrentUICulture = _culture;
        return base.DisposeAsyncCore();
    }

    // ---- the views: Mobile is the base, Tablet and AMP are Linked to it, Desktop has its own copy of it ----

    private static DView Own(string? @base = null, string? version = null, params string[] parts) => new(
        [new DRegion("body", "Section")], [.. parts.Select((p, i) => new DPlacement(p, "body", i))], Mode: DView.Own, Base: @base, BaseVersion: version);

    private static DViews Sample() => new(
        Own(null, null, "prop:headline", "content:a"),
        DView.Inherit(Views.Mobile),
        Own(Views.Mobile, "0000000000000001", "prop:headline", "content:a"),
        DView.Inherit(Views.Mobile));

    private static PostDesignDto Design(int version, DViews views) => new() { PostId = PostId, Version = version, Draft = StudioJson.ToApi(views) };

    private IRenderedComponent<ViewTabs> Tabs()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("ar"); // in the test's own async flow
        var cut = Render<ViewTabs>(p => p.Add(t => t.Session, _session));
        cut.WaitForAssertion(() => cut.FindAll(".cd-views__tab").Count.ShouldBe(4));
        return cut;
    }

    private static AngleSharp.Dom.IElement Tab(IRenderedComponent<ViewTabs> cut, string view) =>
        cut.FindAll(".cd-views__tab").Single(t => t.GetAttribute("data-view") == view);

    private static void OpenMenu(IRenderedComponent<ViewTabs> cut, string view) =>
        cut.FindAll(".cd-views__item").Single(i => i.QuerySelector(".cd-views__tab")!.GetAttribute("data-view") == view)
            .QuerySelector(".cd-views__more")!.Click();

    private List<(string Method, string Path, string Body)> Posts() => [.. _api.Calls.Where(c => c.Method == "POST")];

    // ---- tabs ----

    [Fact]
    public void Each_tab_shows_its_mode_and_an_own_view_whose_base_changed_has_a_dot()
    {
        var cut = Tabs();

        var tablet = Tab(cut, Views.Tablet);
        tablet.ClassList.ShouldContain("is-linked");
        tablet.QuerySelector(".cd-views__mode")!.TextContent.ShouldBe("مرتبط بـالجوال");
        tablet.InnerHtml.ShouldContain("M10 13a5 5"); // Lucide "link"

        var desktop = Tab(cut, Views.Desktop);
        desktop.ClassList.ShouldContain("is-own");
        desktop.QuerySelector(".cd-views__mode").ShouldBeNull();
        desktop.InnerHtml.ShouldContain("circle cx='12' cy='18'".Replace('\'', '"')); // Lucide "git-fork"
        desktop.GetAttribute("title")!.ShouldContain("منسوخ من الجوال");

        // The server says Desktop's base changed since its copy: a dot on its tab, none on the others.
        cut.WaitForAssertion(() => Tab(cut, Views.Desktop).QuerySelector(".cd-views__dot").ShouldNotBeNull());
        Tab(cut, Views.Mobile).QuerySelector(".cd-views__dot").ShouldBeNull();
        Tab(cut, Views.Mobile).QuerySelector(".cd-views__mode").ShouldBeNull();
        _api.Calls.ShouldContain(c => c.Method == "GET" && c.Path.EndsWith("/views/desktop/resync", StringComparison.Ordinal));
        _api.Calls.ShouldNotContain(c => c.Method == "GET" && c.Path.EndsWith("/views/tablet/resync", StringComparison.Ordinal)); // Linked: nothing to compare
    }

    [Fact]
    public void A_tab_selects_its_view()
    {
        var cut = Tabs();

        Tab(cut, Views.Desktop).Click();

        _session.View.ShouldBe(Views.Desktop);
        cut.WaitForAssertion(() => Tab(cut, Views.Desktop).GetAttribute("aria-selected").ShouldBe("true"));
    }

    // ---- commands ----

    [Fact]
    public void Fork_from_a_linked_tabs_menu_is_one_undo_step()
    {
        var cut = Tabs();

        OpenMenu(cut, Views.Tablet);
        cut.FindAll("[role=menuitem]").Select(b => b.GetAttribute("data-command")).ShouldBe(["fork", "link", "link"]); // to Desktop, to AMP
        var fork = cut.Find("[data-command=fork]");
        fork.TextContent.Trim().ShouldBe("نسخ مستقل");
        fork.Click();

        cut.WaitForAssertion(() => _session.Views!.Tablet.Mode.ShouldBe(DView.Own));
        Posts().Single().Path.ShouldBe($"/api/contentdesigner/posts/{PostId}/design/views/tablet/fork");
        Posts().Single().Body.ShouldBe("""{"version":1,"from":null}""");
        cut.FindAll(".cd-views__menu").ShouldBeEmpty();

        _session.Undo();
        _session.Views!.Tablet.LinkedTo.ShouldBe(Views.Mobile);
        _session.CanUndo.ShouldBeFalse();
    }

    [Fact]
    public void Linking_an_own_view_asks_first_and_is_one_undo_step()
    {
        var cut = Tabs();

        OpenMenu(cut, Views.Desktop);
        cut.Find("[data-command=link][data-target=Tablet]").Click();

        Posts().ShouldBeEmpty();
        cut.Find(".cd-views__confirm").TextContent.ShouldContain("سيترك عرض سطح المكتب تخطيطه المستقل ويتبع عرض الجهاز اللوحي");
        cut.Find("[data-command=confirm]").Click();

        cut.WaitForAssertion(() => _session.Views!.Desktop.LinkedTo.ShouldBe(Views.Tablet));
        Posts().Single().Body.ShouldBe("""{"version":1,"base":"Tablet"}""");

        _session.Undo();
        _session.Views!.Desktop.Mode.ShouldBe(DView.Own);
        _session.CanUndo.ShouldBeFalse();
    }

    [Fact]
    public void Cancel_on_the_confirmation_changes_nothing()
    {
        var cut = Tabs();

        OpenMenu(cut, Views.Desktop);
        cut.Find("[data-command=fork][data-target=Tablet]").Click(); // an Own view's «انسخ من…» drops its layout too
        cut.Find("[data-command=cancel]").Click();

        Posts().ShouldBeEmpty();
        _session.CanUndo.ShouldBeFalse();
        cut.FindAll("[role=menuitem]").ShouldNotBeEmpty(); // back to the menu
    }

    [Fact]
    public void Resync_opens_the_registered_window_for_the_view()
    {
        var cut = Tabs();

        OpenMenu(cut, Views.Desktop);
        cut.Find("[data-command=resync]").Click();

        cut.WaitForAssertion(() => _dialogs.Shown.ShouldNotBeNull());
        _dialogs.Shown!.Value.Id.ShouldBe(ResyncView.Dialog);
        _dialogs.Shown.Value.Parameters.GetProperty("postId").GetInt32().ShouldBe(PostId);
        _dialogs.Shown.Value.Parameters.GetProperty("view").GetString().ShouldBe("desktop");
    }

    [Theory]
    [InlineData(Views.Mobile)]
    [InlineData(Views.Tablet)]
    [InlineData(Views.Desktop)]
    [InlineData(Views.Amp)]
    public void The_command_menu_opens_under_the_tab_that_was_clicked(string view)
    {
        var cut = Tabs();

        OpenMenu(cut, view);

        var menu = cut.Find(".cd-views__menu");
        menu.GetAttribute("data-anchor").ShouldBe(view);
        menu.GetAttribute("aria-label").ShouldBe("أوامر عرض " + Views.Label(view));
        // The menu is outside the scrolling strip (it would be clipped there) and the page places it under that tab.
        cut.Find(".cd-views").QuerySelector(".cd-views__menu").ShouldBeNull();
        JSInterop.Invocations.Count(i => i.Identifier == "contentDesigner.viewTabs.place").ShouldBeGreaterThan(0);
    }

    [Fact]
    public void The_menu_follows_the_chevron_clicked_last()
    {
        var cut = Tabs();

        OpenMenu(cut, Views.Desktop);
        cut.Find(".cd-views__menu").GetAttribute("data-anchor").ShouldBe(Views.Desktop);
        OpenMenu(cut, Views.Tablet); // another tab's chevron moves it
        cut.Find(".cd-views__menu").GetAttribute("data-anchor").ShouldBe(Views.Tablet);
        OpenMenu(cut, Views.Tablet); // the same one closes it
        cut.FindAll(".cd-views__menu").ShouldBeEmpty();
    }

    [Fact]
    public void The_tab_strip_is_a_scrolling_strip_that_keeps_the_active_tab_in_view_in_order()
    {
        var cut = Tabs();

        // Every tab is in the strip, in the model's order (the page's direction mirrors it); the strip scrolls sideways
        // when narrow (contentdesigner.css) and reveals the active tab (module.js).
        cut.FindAll(".cd-views .cd-views__tab").Select(t => t.GetAttribute("data-view")).ShouldBe([Views.Mobile, Views.Tablet, Views.Desktop, Views.Amp]);
        JSInterop.Invocations.Count(i => i.Identifier == "contentDesigner.viewTabs.reveal").ShouldBe(1);
        _session.SelectView(Views.Amp);
        cut.Render();
        cut.WaitForAssertion(() => JSInterop.Invocations.Count(i => i.Identifier == "contentDesigner.viewTabs.reveal").ShouldBe(2));

        var css = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Module.ContentDesigner", "wwwroot", "contentdesigner.css"));
        css.ShouldContain(".cd-viewtabs .cd-views { overflow-x: auto;");
    }

    [Fact]
    public void A_linked_view_offers_no_resync_and_the_base_view_offers_no_fork_of_itself()
    {
        var cut = Tabs();

        OpenMenu(cut, Views.Tablet);
        cut.FindAll("[data-command=resync]").ShouldBeEmpty();
        OpenMenu(cut, Views.Tablet); // closes it
        OpenMenu(cut, Views.Mobile);
        cut.FindAll("[data-command=resync]").ShouldBeEmpty(); // Mobile has no base
        // Mobile may be linked to Desktop (Own), but not to Tablet or AMP, which follow it: that would loop.
        cut.FindAll("[data-command=link]").Select(b => b.GetAttribute("data-target")).ShouldBe([Views.Desktop]);
    }

    // ---- the re-sync window ----

    [Fact]
    public void The_resync_window_declares_its_id_and_opens_right_to_left()
    {
        var dialog = typeof(ResyncViewWindow).GetCustomAttribute<ClientDialogAttribute>()!;
        dialog.Id.ShouldBe("Module.ContentDesigner/resync-view");
        dialog.Window.ShouldBeTrue();
        dialog.Permissions.ShouldBe(["contentdesigner.arrange"]);
        dialog.Title.ShouldBe("مزامنة مع الأساس");
    }

    [Fact]
    public void The_resync_window_applies_only_the_changes_picked()
    {
        // No studio open for the post (StudioSessions is shared by every test: none is added here): the window goes through the
        // API. Through an open studio's session it is one undo step (the next test).
        CultureInfo.CurrentUICulture = new CultureInfo("ar");
        var dialog = new Reference(new { postId = PostId, view = "desktop" });

        var cut = Render<ResyncViewWindow>(p => p.AddCascadingValue<IDialogReference>(dialog));

        cut.WaitForAssertion(() => cut.FindAll("[data-change]").Count.ShouldBe(3));
        cut.Find(".cd-resync").GetAttribute("dir").ShouldBe("rtl");
        cut.Markup.ShouldContain("تغييرات الأساس (٣)"); // Arabic-Indic digits
        // Every change starts picked but the conflict.
        Box(cut, "placement:content:a/hidden").HasAttribute("checked").ShouldBeTrue();
        Box(cut, "placement:prop:headline/span").HasAttribute("checked").ShouldBeTrue();
        Box(cut, "placement:content:a/tokens").HasAttribute("checked").ShouldBeFalse();
        cut.Find(".is-conflict").TextContent.ShouldContain("تعارض");

        Box(cut, "placement:prop:headline/span").Change(false);
        cut.Find("[data-command=apply]").TextContent.ShouldBe("خذ التغييرات المختارة (١)");
        cut.Find("[data-command=apply]").Click();

        cut.WaitForAssertion(() => dialog.Closed.ShouldNotBeNull());
        Posts().Single().Path.ShouldBe($"/api/contentdesigner/posts/{PostId}/design/views/desktop/resync");
        Posts().Single().Body.ShouldBe("""{"version":1,"changes":["placement:content:a/hidden"]}""");
        JsonSerializer.Serialize(dialog.Closed).ShouldBe("""{"applied":true,"changes":["placement:content:a/hidden"]}""");
    }

    [Fact]
    public async Task Through_the_studio_a_resync_of_the_picked_changes_is_one_undo_step()
    {
        var model = new ResyncView(PostId, Views.Desktop, () => throw new InvalidOperationException("through the session"), _session);
        await model.LoadAsync(Xunit.TestContext.Current.CancellationToken);
        model.Picked.ShouldBe(["placement:content:a/hidden", "placement:prop:headline/span"], ignoreOrder: true); // not the conflict
        model.Pick("placement:prop:headline/span", false);

        (await model.ApplyAsync(Xunit.TestContext.Current.CancellationToken)).ShouldBeTrue(_session.Error);

        Posts().Single().Body.ShouldBe("""{"version":1,"changes":["placement:content:a/hidden"]}""");
        _session.Views!.Desktop.BaseVersion.ShouldBe("0000000000000002");
        _session.Undo();
        _session.Views!.Desktop.BaseVersion.ShouldBe("0000000000000001");
        _session.CanUndo.ShouldBeFalse();
    }

    [Fact]
    public void The_resync_window_with_nothing_picked_only_marks_the_view_re_synced()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("ar");
        var dialog = new Reference(new { postId = PostId, view = "desktop" });
        var cut = Render<ResyncViewWindow>(p => p.AddCascadingValue<IDialogReference>(dialog));
        cut.WaitForAssertion(() => cut.FindAll("[data-change]").Count.ShouldBe(3));

        cut.Find("[data-pick=none]").Click();
        cut.Find("[data-command=apply]").TextContent.ShouldBe("أبقِ العرض كما هو (علّمه متزامنًا)");
        cut.Find("[data-command=apply]").Click();

        cut.WaitForAssertion(() => dialog.Closed.ShouldNotBeNull());
        Posts().Single().Body.ShouldBe("""{"version":1,"changes":[]}""");
    }

    [Fact]
    public void A_base_change_the_view_has_itself_is_shown_as_already_the_same_unchecked_and_not_counted()
    {
        _api.ViewHidTooItself = true;
        var dialog = new Reference(new { postId = PostId, view = "desktop" });
        var cut = Render<ResyncViewWindow>(p => p.AddCascadingValue<IDialogReference>(dialog));
        cut.WaitForAssertion(() => cut.FindAll("[data-change]").Count.ShouldBe(3));

        var same = Box(cut, "placement:content:a/hidden");
        same.HasAttribute("checked").ShouldBeFalse();
        same.HasAttribute("disabled").ShouldBeTrue();
        same.ParentElement!.ClassList.ShouldContain("is-same");
        same.ParentElement.QuerySelector("[data-same]")!.TextContent.ShouldBe("مطابق بالفعل");
        cut.FindAll("[data-same]").Count.ShouldBe(1); // not the others, not the conflict
        Box(cut, "placement:prop:headline/span").HasAttribute("checked").ShouldBeTrue();
        cut.Markup.ShouldContain("تغييرات الأساس (٢)"); // the same one is not counted
        cut.Find("[data-command=apply]").TextContent.ShouldBe("خذ التغييرات المختارة (١)");

        cut.Find("[data-pick=all]").Click(); // «اختر الكل» does not pick it either
        Box(cut, "placement:content:a/hidden").HasAttribute("checked").ShouldBeFalse();
        cut.Find("[data-command=apply]").TextContent.ShouldBe("خذ التغييرات المختارة (٢)");
    }

    [Fact]
    public void Without_an_identical_change_in_the_view_nothing_is_already_the_same()
    {
        var dialog = new Reference(new { postId = PostId, view = "desktop" });
        var cut = Render<ResyncViewWindow>(p => p.AddCascadingValue<IDialogReference>(dialog));
        cut.WaitForAssertion(() => cut.FindAll("[data-change]").Count.ShouldBe(3));

        cut.FindAll("[data-same]").ShouldBeEmpty();
        cut.Markup.ShouldContain("تغييرات الأساس (٣)");
    }

    private static AngleSharp.Dom.IElement Box(IRenderedComponent<ResyncViewWindow> cut, string change) =>
        cut.FindAll("[data-change]").Single(b => b.GetAttribute("data-change") == change);

    // ---- «يطبَّق على» ----

    [Fact]
    public void The_chips_name_the_view_and_the_views_linked_to_it()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("ar");
        var cut = Render<AppliesToChips>(p => p.Add(c => c.Session, _session));

        // From Mobile, an edit reaches Mobile and the views Linked to it (Tablet, AMP), not Desktop (its own copy).
        Chips(cut).ShouldBe([Views.Mobile, Views.Tablet, Views.Amp]);
        cut.Find(".cd-applies__label").TextContent.ShouldBe("يطبَّق على");

        _session.SelectView(Views.Desktop);
        cut.Render();
        Chips(cut).ShouldBe([Views.Desktop]);

        // In a Linked view an edit gives it its own copy: only it changes, and the chip strip says so.
        _session.SelectView(Views.Tablet);
        cut.Render();
        Chips(cut).ShouldBe([Views.Tablet]);
        cut.Find(".cd-applies__note").TextContent.ShouldContain("لا يتغيّر عرض الجوال");
    }

    [Fact]
    public void A_chip_switches_to_its_view()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("ar");
        var cut = Render<AppliesToChips>(p => p.Add(c => c.Session, _session));

        cut.FindAll(".cd-chip").Single(c => c.GetAttribute("data-view") == Views.Amp).Click();

        _session.View.ShouldBe(Views.Amp);
    }

    private static List<string?> Chips(IRenderedComponent<AppliesToChips> cut) =>
        [.. cut.FindAll(".cd-chip").Select(c => c.GetAttribute("data-view"))];

    // ---- Problems ----

    [Fact]
    public void Mobile_missing_a_block_desktop_shows_goes_to_that_block_in_desktop()
    {
        var problem = new StudioProblem(new DesignProblem
        {
            Severity = ProblemSeverity.Warning, Code = "mobile-missing", Path = "/desktop/placements/1", View = new View { Value = ViewKind.Mobile },
            Message = "عرض الجوال لا يُظهر «content:a» الذي يُظهره عرض سطح المكتب"
        }, null, null, "m");

        var target = ProblemTargets.Of(problem, _session.Views, null).ShouldNotBeNull();

        target.View.ShouldBe(Views.Desktop);
        target.Id.ShouldBe("content:a");
        // Marked on the desktop canvas, where the block is.
        ProblemTargets.Marks([problem], Views.Desktop, _session.Views, null).ShouldContainKey("content:a");
        ProblemTargets.Marks([problem], Views.Mobile, _session.Views, null).ShouldBeEmpty();
    }

    // ---- fakes ----

    private sealed class Api : HttpMessageHandler, IHttpClientFactory
    {
        public List<(string Method, string Path, string Body)> Calls { get; } = [];

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false) { BaseAddress = new Uri("http://localhost/") };

        /// <summary>The Desktop view hid <c>content:a</c> itself, as the base did: that base change is already the same.</summary>
        public bool ViewHidTooItself { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            lock (Calls) Calls.Add((request.Method.Method, path, body));
            var root = $"/api/contentdesigner/posts/{PostId}/design/views/";
            var sample = Sample();
            return path switch
            {
                _ when path == root + "desktop/resync" && request.Method == HttpMethod.Get => Json($$"""
                    { "view": "Desktop", "base": "Mobile", "baseVersion": "0000000000000001", "currentVersion": "0000000000000002", "ancestorFound": true,
                      "upToDate": false,
                      "changes": [
                        { "id": "placement:content:a/hidden", "change": { "op": "hidden", "target": "placement", "id": "content:a" }, "conflict": false },
                        { "id": "placement:prop:headline/span", "change": { "op": "changed", "target": "placement", "id": "prop:headline", "property": "span", "before": null, "after": "6" }, "conflict": false },
                        { "id": "placement:content:a/tokens", "change": { "op": "changed", "target": "placement", "id": "content:a", "property": "tokens", "tokens": [ { "token": "tone", "before": null, "after": "accent" } ] }, "conflict": true }
                      ],
                      "viewChanges": [ { "op": "changed", "target": "placement", "id": "content:a", "property": "tokens", "tokens": [ { "token": "tone", "before": null, "after": "muted" } ] }{{(ViewHidTooItself ? ""","""+""" { "op": "hidden", "target": "placement", "id": "content:a" } """ : "")}} ] }
                    """),
                _ when path == $"/api/contentdesigner/posts/{PostId}/design" && request.Method == HttpMethod.Get => Json(Design(1, sample)),
                _ when path == root + "tablet/fork" => Json(Design(2, sample with { Tablet = Own(Views.Mobile, "0000000000000002", "prop:headline", "content:a") })),
                _ when path == root + "desktop/fork" => Json(Design(2, sample with { Desktop = Own(Views.Tablet, "0000000000000003", "prop:headline", "content:a") })),
                _ when path == root + "desktop/link" => Json(Design(2, sample with { Desktop = DView.Inherit(Views.Tablet) })),
                _ when path == root + "desktop/resync" => Json(Design(2, sample with { Desktop = sample.Desktop with { BaseVersion = "0000000000000002" } })),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("") }
            };
        }

        private static HttpResponseMessage Json(object answer) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(answer as string ?? JsonSerializer.Serialize(answer, JsonSerializerOptions.Web), System.Text.Encoding.UTF8, "application/json")
        };
    }

    private sealed class Dialogs : IModuleDialogs
    {
        public (string Id, JsonElement Parameters)? Shown { get; private set; }

        public Task<DialogResult> ShowAsync(string dialogId, object? parameters = null, DialogOptions? options = null, CancellationToken cancellationToken = default)
        {
            Shown = (dialogId, JsonSerializer.SerializeToElement(parameters, JsonSerializerOptions.Web));
            return Task.FromResult(DialogResult.Cancel());
        }

        public bool IsAvailable(string dialogId) => dialogId == ResyncView.Dialog;

        public IReadOnlyList<ModuleDialogInfo> FindProviders(string capability) => [];
    }

    private sealed class Reference(object? parameters) : IDialogReference
    {
        public string Id => "test";
        public JsonElement? Parameters => DialogResult.ToJson(parameters);
        public object? Closed { get; private set; }
        public bool Canceled { get; private set; }

        public T? GetParameters<T>() => Parameters is { } json ? json.Deserialize<T>(JsonSerializerOptions.Web) : default;
        public void Close(object? data = null) => Closed = data;
        public void Cancel() => Canceled = true;
    }
}
