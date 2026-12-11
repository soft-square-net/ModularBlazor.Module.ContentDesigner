using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.MudTail;
using soft.square.net.ModularBlazor.Abstractions.Preferences;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Share.All;
using soft.square.net.Module.ContentDesigner.Panels;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// The All views board and the Layout manager (new studio layout plan, S5): the structure × views matrix and the badges from
/// a sample design, the view buttons and the views permission, the tenant defaults (read, write, permission, 16 KiB),
/// which layout wins (user, then tenant, then built-in), the user's named layouts, the Layout menu, and the Layout manager
/// hidden without <c>layouts.manage</c>.
/// </summary>
public sealed class StudioLayoutsS5Tests : BunitContext
{
    private const int PostId = 9455;
    private const string Layout = """{"version":1,"root":null,"left":[],"right":[]}""";
    private static CancellationToken Ct => Xunit.TestContext.Current.CancellationToken;
    private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;
    private readonly Backend _backend = new();

    public StudioLayoutsS5Tests()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("ar");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IHttpClientFactory>(_backend);
        Services.AddSingleton<IPageContext>(new Context());
        Services.AddSingleton(NSubstitute.Substitute.For<IModuleDialogs>());
        Services.AddSingleton(sp => new MudTailRuntime(sp.GetRequiredService<Microsoft.JSInterop.IJSRuntime>()));
    }

    protected override ValueTask DisposeAsyncCore()
    {
        CultureInfo.CurrentUICulture = _culture;
        return base.DisposeAsyncCore();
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

    /// <summary>The module's API: post rights, a layout defaults table that behaves like the server's, and a record of every call.</summary>
    private sealed class Backend : HttpMessageHandler, IHttpClientFactory
    {
        public string Rights { get; set; } = RightsJson();
        public Dictionary<string, (string? Layout, string[] Hidden)> Defaults { get; } = [];
        public List<string> Calls { get; } = [];
        public bool Refuse { get; set; }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false) { BaseAddress = new Uri("http://localhost/") };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Calls.Add($"{request.Method} {path} {body}".TrimEnd());
            HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            if (path == $"/api/contentdesigner/posts/{PostId}/rights") return Json(Rights);
            if (path == "/api/contentdesigner/studio-layouts" && request.Method == HttpMethod.Get)
                return Json(JsonSerializer.Serialize(Defaults.Select(d => Row(d.Key, d.Value.Layout, d.Value.Hidden))));
            if (path.StartsWith("/api/contentdesigner/studio-layouts/", StringComparison.Ordinal))
            {
                if (Refuse) return new HttpResponseMessage(HttpStatusCode.Forbidden);
                var workspace = path[(path.LastIndexOf('/') + 1)..];
                if (request.Method == HttpMethod.Delete)
                {
                    Defaults.Remove(workspace);
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                }
                using var document = JsonDocument.Parse(body);
                var layout = document.RootElement.TryGetProperty("layout", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString() : null;
                var hidden = document.RootElement.TryGetProperty("hidden", out var h) ? h.EnumerateArray().Select(x => x.GetString()!).ToArray() : [];
                Defaults[workspace] = (layout, hidden);
                return Json(JsonSerializer.Serialize(Row(workspace, layout, hidden)));
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static object Row(string workspace, string? layout, string[] hidden) =>
            new { workspace, layout, hidden, updatedBy = "admin-1", updatedAt = "2026-12-11T09:00:00Z" };
    }

    private static string RightsJson(bool views = true) =>
        $$"""{ "postId": {{PostId}}, "canArrange": true, "canPublish": false, "canStructure": true, "canViews": {{(views ? "true" : "false")}}, "canSource": true, "canManageLayouts": true }""";

    private static ContributionContext Open() =>
        new("contentdesigner.pane", StudioKeys.Post, PostId.ToString(CultureInfo.InvariantCulture));

    private static DView Own(string? @base, params (string Part, bool Hidden, bool Settings)[] parts) => new(
        [new DRegion("body", "Section")],
        [.. parts.Select((p, i) => new DPlacement(p.Part, "body", i, p.Hidden, Tokens: p.Settings ? new Dictionary<string, string> { ["color"] = "primary" } : null))],
        Mode: DView.Own, Base: @base);

    /// <summary>Mobile (the base): headline, content:a, content:b. Tablet follows Mobile. Desktop is its own copy: content:b hidden, headline restyled, an extra part. AMP follows Desktop.</summary>
    private static DViews Sample() => new(
        Own(null, ("prop:headline", false, false), ("content:a", false, false), ("content:b", false, false)),
        DView.Inherit(Views.Mobile),
        Own(Views.Mobile, ("prop:headline", false, true), ("content:a", false, false), ("content:b", true, false), ("content:c", false, false)),
        DView.Inherit(Views.Desktop));

    private async Task<StudioSession> SessionAsync(bool views = true)
    {
        _backend.Rights = RightsJson(views);
        var client = new ContentDesignerClient(_backend.CreateClient(""));
        var session = new StudioSession(PostId, () => client, e => e.Message, (_, _) => ValueTask.CompletedTask);
        session.TakeDesign(new PostDesignDto { PostId = PostId, Version = 1, Draft = StudioJson.ToApi(Sample()) }, clearHistory: true);
        await session.VerifyRightsAsync(Ct);
        StudioSessions.Add(session);
        return session;
    }

    private sealed class Cleanup(Action action) : IDisposable { public void Dispose() => action(); }

    private static Cleanup Forget(StudioSession session) => new(() =>
    {
        StudioSessions.Remove(session);
        if (StudioLayoutHosts.Find(PostId) is { } host) StudioLayoutHosts.Remove(PostId, host);
    });

    // ───────────── the matrix and the badges ─────────────

    [Fact]
    public void The_matrix_says_where_each_part_is_shown_hidden_or_absent_and_has_its_own_settings()
    {
        var rows = AllViewsMatrix.Build(Sample(), Views.All, part => part);

        rows.Select(r => r.Part).ShouldBe(["prop:headline", "content:a", "content:b", "content:c"]);
        var headline = rows.Single(r => r.Part == "prop:headline");
        headline.Cells[Views.Mobile].ShouldBe(new MatrixCell(PartState.Shown, false));
        headline.Cells[Views.Desktop].ShouldBe(new MatrixCell(PartState.Shown, true)); // ◆ its own settings there
        headline.Cells[Views.Amp].ShouldBe(headline.Cells[Views.Desktop]); // a Linked view shows what its source shows
        headline.Differs.ShouldBeTrue();

        var b = rows.Single(r => r.Part == "content:b");
        b.Cells[Views.Mobile].State.ShouldBe(PartState.Shown);
        b.Cells[Views.Tablet].State.ShouldBe(PartState.Shown);
        b.Cells[Views.Desktop].State.ShouldBe(PartState.Hidden);
        rows.Single(r => r.Part == "content:c").Cells[Views.Mobile].State.ShouldBe(PartState.Absent);
        rows.Single(r => r.Part == "content:a").Differs.ShouldBeFalse();
    }

    [Fact]
    public void A_view_that_is_not_offered_has_no_column()
    {
        var rows = AllViewsMatrix.Build(Sample(), Views.Web, part => part);

        rows.ShouldAllBe(r => r.Cells.Keys.SequenceEqual(Views.Web));
    }

    [Fact]
    public void The_badges_say_own_or_linked_the_base_and_whether_the_base_changed()
    {
        var badges = AllViewsMatrix.Badges(Sample(), Views.All, new HashSet<string> { Views.Desktop, Views.Tablet });

        badges.Single(b => b.View == Views.Mobile).ShouldBe(new ViewBadge(Views.Mobile, false, null, false, 3, 0)); // the view the others start from
        badges.Single(b => b.View == Views.Tablet).ShouldBe(new ViewBadge(Views.Tablet, true, Views.Mobile, false, 3, 0)); // Linked views are never out of date
        badges.Single(b => b.View == Views.Desktop).ShouldBe(new ViewBadge(Views.Desktop, false, Views.Mobile, true, 3, 1));
        badges.Single(b => b.View == Views.Amp).ShouldBe(new ViewBadge(Views.Amp, true, Views.Desktop, false, 3, 1));
    }

    // ───────────── the All views pane ─────────────

    [Fact]
    public async Task The_pane_draws_a_frame_per_view_with_badges_and_the_matrix()
    {
        var session = await SessionAsync();
        using var _ = Forget(session);

        var cut = Render<AllViewsPanel>(p => p.Add(t => t.Context, Open()));

        cut.FindAll(".cd-allviews-frame").Count.ShouldBe(session.OfferedViews.Count);
        cut.Find("[data-view=Mobile] [data-badge=base]").ShouldNotBeNull();
        cut.Find("[data-view=Tablet] [data-badge=linked]").ShouldNotBeNull();
        cut.Find("[data-view=Desktop] [data-badge=own]").ShouldNotBeNull();
        cut.Find("[data-view=Desktop] [data-badge=base-of]").ShouldNotBeNull();
        cut.FindAll(".cd-allviews-matrix tbody tr").Count.ShouldBe(4);
        cut.Find("tr[data-part='content:b'] td[data-state=hidden]").ShouldNotBeNull();
        cut.Find("tr[data-part='prop:headline'] td[data-own=true]").ShouldNotBeNull();
        cut.Find("tr[data-part='content:c'] td[data-state=absent]").ShouldNotBeNull();
    }

    [Fact]
    public async Task A_stale_own_view_shows_the_out_of_date_badge()
    {
        var session = await SessionAsync();
        using var _ = Forget(session);
        var stale = typeof(StudioSession).GetField("_baseChanged", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        stale.SetValue(session, new HashSet<string> { Views.Desktop });

        var cut = Render<AllViewsPanel>(p => p.Add(t => t.Context, Open()));

        cut.Find("[data-view=Desktop] [data-badge=out-of-date]").ShouldNotBeNull();
        cut.FindAll("[data-view=Mobile] [data-badge=out-of-date]").ShouldBeEmpty();
    }

    [Fact]
    public async Task The_view_buttons_are_off_without_the_views_permission()
    {
        var session = await SessionAsync(views: false);
        using var _ = Forget(session);

        var cut = Render<AllViewsPanel>(p => p.Add(t => t.Context, Open()));

        var buttons = cut.FindAll(".cd-allviews-frame__actions button");
        buttons.Count.ShouldBeGreaterThan(0);
        buttons.ShouldAllBe(b => b.HasAttribute("disabled"));
        buttons.ShouldAllBe(b => (b.GetAttribute("title") ?? "").Length > 0); // says why
    }

    [Fact]
    public async Task The_view_buttons_call_the_view_endpoints_with_the_views_permission()
    {
        var session = await SessionAsync(views: true);
        using var _ = Forget(session);
        var cut = Render<AllViewsPanel>(p => p.Add(t => t.Context, Open()));
        cut.FindAll(".cd-allviews-frame__actions button").ShouldAllBe(b => !b.HasAttribute("disabled"));
        _backend.Calls.Clear();

        cut.Find("[data-view=Tablet] [data-command=fork]").Click(); // «نسخ مستقل» of a Linked view: no confirmation

        cut.WaitForAssertion(() => _backend.Calls.ShouldContain(c => c.StartsWith("POST ", StringComparison.Ordinal) && c.Contains("fork", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task Linking_an_own_view_asks_first_and_then_calls_link()
    {
        var session = await SessionAsync(views: true);
        using var _ = Forget(session);
        var cut = Render<AllViewsPanel>(p => p.Add(t => t.Context, Open()));
        _backend.Calls.Clear();

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-view=Desktop] [data-command=link]").Click(); // retried: a render in flight can swallow the click
            cut.Find("[data-view=Desktop] .cd-allviews-confirm").ShouldNotBeNull();
        });
        _backend.Calls.ShouldNotContain(c => c.Contains("link", StringComparison.OrdinalIgnoreCase)); // nothing yet
        cut.WaitForAssertion(() => cut.Find("[data-view=Desktop] [data-command=confirm]").Click());
        cut.WaitForAssertion(() => _backend.Calls.ShouldContain(c => c.StartsWith("POST ", StringComparison.Ordinal) && c.Contains("link", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task Re_sync_opens_the_re_sync_window_of_the_view()
    {
        var session = await SessionAsync(views: true);
        using var _ = Forget(session);
        var dialogs = Services.GetRequiredService<IModuleDialogs>();
        dialogs.IsAvailable(ResyncView.Dialog).Returns(true);
        var cut = Render<AllViewsPanel>(p => p.Add(t => t.Context, Open()));

        cut.Find("[data-view=Desktop] [data-command=resync]").Click();

        await dialogs.Received(1).ShowAsync(ResyncView.Dialog, NSubstitute.Arg.Any<object>(), NSubstitute.Arg.Any<DialogOptions>());
    }

    // ───────────── which layout wins ─────────────

    [Fact]
    public void The_users_layout_wins_over_the_tenants_and_the_tenants_over_the_built_in()
    {
        const string user = """{"who":"user"}""", tenantJson = """{"who":"tenant"}""", builtIn = """{"who":"built-in"}""";
        var tenant = new TenantLayout("editor", tenantJson, []);

        LayoutPrecedence.Resolve(user, tenant, builtIn).ShouldBe((LayoutSource.User, user));
        LayoutPrecedence.Resolve(null, tenant, builtIn).ShouldBe((LayoutSource.Tenant, tenantJson));
        LayoutPrecedence.Resolve(null, null, builtIn).ShouldBe((LayoutSource.BuiltIn, builtIn));
        LayoutPrecedence.Resolve("not json", new TenantLayout("editor", "[]", []), builtIn).ShouldBe((LayoutSource.BuiltIn, builtIn)); // a bad value never wins
        LayoutPrecedence.Resolve(null, new TenantLayout("editor", null, ["ai"]), builtIn).ShouldBe((LayoutSource.BuiltIn, builtIn)); // hides panes only
        LayoutPrecedence.Initial(tenant, builtIn).ShouldBe(tenantJson); // Reset layout: the tenant's, then the built-in
        LayoutPrecedence.Initial(null, builtIn).ShouldBe(builtIn);
    }

    private static PlacedPane Pane(string local, PanePlace place = PanePlace.Right) =>
        new(Contribution(local, place == PanePlace.Document), place);

    private static ShellContribution Contribution(string local, bool document = false) =>
        new("contentdesigner:" + local, ShellContributionKinds.DockPanel, local, "X") { ForStudio = StudioKeys.StudioNew, Document = document };

    [Fact]
    public void Panes_the_tenant_hides_are_not_offered_and_the_merge_drops_them_but_still_adds_new_ones()
    {
        IReadOnlyList<PlacedPane> panes = [Pane("canvas", PanePlace.Document), Pane("properties"), Pane("ai"), Pane("seo"), Pane("layouts")];
        var tenant = new TenantLayout("editor", null, ["ai", "canvas", "layouts"]);

        var offered = LayoutPrecedence.Offered(panes, tenant);

        offered.Select(p => StudioWorkspaces.LocalId(p.Pane.Id)).ShouldBe(["canvas", "properties", "seo", "layouts"]); // the required ones stay
        var saved = JsonSerializer.Serialize(new
        {
            version = 1,
            root = new { type = "group", id = "g0", weight = 1, panels = new[] { new { id = "p1", key = "contentdesigner:ai", title = "ai" }, new { id = "p2", key = "contentdesigner:canvas", title = "canvas" } } },
            left = Array.Empty<object>(), right = Array.Empty<object>()
        });
        var merged = DockLayouts.Merge(saved, StudioWorkspaces.MergeCatalog(offered));
        merged.Dropped.ShouldContain("contentdesigner:ai");
        merged.Added.ShouldBe(["contentdesigner:properties", "contentdesigner:seo", "contentdesigner:layouts"], ignoreOrder: true);
        LayoutPrecedence.Offered(panes, null).ShouldBe(panes);
    }

    // ───────────── the tenant defaults through the API ─────────────

    [Fact]
    public async Task The_tenant_defaults_are_read_written_and_restored_through_the_API()
    {
        var store = new TenantLayouts(() => new ContentDesignerClient(_backend.CreateClient("")));
        (await store.ListAsync(Ct)).ShouldBeEmpty();

        var saved = await store.SetAsync("editor", Layout, ["ai"], Ct);

        saved.ShouldNotBeNull().Workspace.ShouldBe("editor");
        saved.Hidden.ShouldBe(["ai"]);
        var read = (await store.ListAsync(Ct)).Single();
        read.Layout.ShouldBe(Layout);
        (await store.RestoreAsync("editor", Ct)).ShouldBeTrue();
        (await store.ListAsync(Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_write_the_server_refuses_says_so_and_a_value_over_16_KiB_is_not_even_sent()
    {
        var store = new TenantLayouts(() => new ContentDesignerClient(_backend.CreateClient("")));
        _backend.Refuse = true;
        (await store.SetAsync("editor", Layout, [], Ct)).ShouldBeNull();
        (await store.RestoreAsync("editor", Ct)).ShouldBeFalse();

        _backend.Refuse = false;
        _backend.Calls.Clear();
        var big = "{\"x\":\"" + new string('a', TenantLayouts.MaxBytes) + "\"}";
        TenantLayouts.Fits(big, []).ShouldBeFalse();
        (await store.SetAsync("editor", big, [], Ct)).ShouldBeNull();
        _backend.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_server_that_does_not_answer_means_no_defaults_not_a_broken_studio()
    {
        var store = new TenantLayouts(() => new ContentDesignerClient(new HttpClient(new Failing()) { BaseAddress = new Uri("http://localhost/") }));

        (await store.ListAsync(Ct)).ShouldBeEmpty();
    }

    private sealed class Failing : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => throw new HttpRequestException("down");
    }

    // ───────────── named layouts ─────────────

    [Fact]
    public async Task A_named_layout_is_kept_listed_loaded_and_deleted_per_workspace()
    {
        var preferences = new InMemoryUserPreferences();
        var named = new NamedLayouts(preferences);

        (await named.SaveAsync("editor", "مكتب الصباح", Layout, Ct)).ShouldBe(NamedLayouts.SaveResult.Saved);
        (await named.SaveAsync("editor", "night", Layout, Ct)).ShouldBe(NamedLayouts.SaveResult.Saved);
        (await named.SaveAsync("designer", "other", Layout, Ct)).ShouldBe(NamedLayouts.SaveResult.Saved);

        (await named.ListAsync("editor", Ct)).Count.ShouldBe(2);
        (await named.ListAsync("editor", Ct)).ShouldContain("مكتب الصباح");
        (await named.ListAsync("designer", Ct)).ShouldBe(["other"]);
        (await named.LoadAsync("editor", "مكتب الصباح", Ct)).ShouldNotBeNull().ShouldBe(Layout);
        (await named.DeleteAsync("editor", "night", Ct)).ShouldBeTrue();
        (await named.ListAsync("editor", Ct)).ShouldBe(["مكتب الصباح"]);
        (await named.LoadAsync("editor", "night", Ct)).ShouldBeNull();
    }

    [Theory]
    [InlineData("night")]
    [InlineData("مكتب الصباح")]
    [InlineData("  spaced   name ")]
    public void A_name_always_becomes_a_valid_preference_key_under_the_workspace(string name)
    {
        var key = NamedLayouts.Key("editor", name);

        key.ShouldStartWith("studio.layout/editor/");
        UserPreferenceLimits.IsValidKey(key).ShouldBeTrue();
        NamedLayouts.Key("editor", name).ShouldBe(key); // stable
        NamedLayouts.Key("designer", name).ShouldNotBe(key);
    }

    [Fact]
    public async Task A_name_that_is_empty_or_too_long_is_refused()
    {
        var named = new NamedLayouts(new InMemoryUserPreferences());

        (await named.SaveAsync("editor", "   ", Layout, Ct)).ShouldBe(NamedLayouts.SaveResult.BadName);
        (await named.SaveAsync("editor", new string('a', NamedLayouts.MaxNameLength + 1), Layout, Ct)).ShouldBe(NamedLayouts.SaveResult.BadName);
        (await named.SaveAsync("editor", new string('ع', NamedLayouts.MaxNameLength), Layout, Ct)).ShouldBe(NamedLayouts.SaveResult.Saved);
    }

    [Fact]
    public async Task Named_layouts_are_bounded_in_number_and_in_size()
    {
        var named = new NamedLayouts(new InMemoryUserPreferences());
        for (var i = 0; i < NamedLayouts.MaxNames; i++)
            (await named.SaveAsync("editor", "layout " + i, Layout, Ct)).ShouldBe(NamedLayouts.SaveResult.Saved);

        (await named.SaveAsync("editor", "one too many", Layout, Ct)).ShouldBe(NamedLayouts.SaveResult.TooMany);
        (await named.SaveAsync("editor", "layout 3", """{"changed":true}""", Ct)).ShouldBe(NamedLayouts.SaveResult.Saved); // an old name is replaced
        (await named.ListAsync("editor", Ct)).Count.ShouldBe(NamedLayouts.MaxNames);
        var big = "{\"x\":\"" + new string('a', UserPreferenceLimits.MaxValueBytes) + "\"}";
        (await named.SaveAsync("editor", "layout 4", big, Ct)).ShouldBe(NamedLayouts.SaveResult.TooLarge);
        (await named.SaveAsync("editor", "layout 4", "[1]", Ct)).ShouldBe(NamedLayouts.SaveResult.NotKept);
    }

    [Fact]
    public async Task Without_a_preferences_service_nothing_is_kept_and_nothing_breaks()
    {
        var named = new NamedLayouts(null);

        (await named.SaveAsync("editor", "x", Layout, Ct)).ShouldBe(NamedLayouts.SaveResult.NotKept);
        (await named.ListAsync("editor", Ct)).ShouldBeEmpty();
        (await named.LoadAsync("editor", "x", Ct)).ShouldBeNull();
    }

    // ───────────── the Layout menu ─────────────

    private IRenderedComponent<StudioToolbar> Toolbar(IReadOnlyList<string> names, bool manage, List<string> events)
    {
        var cut = Render<StudioToolbar>(p => p
            .Add(t => t.Commands, [])
            .Add(t => t.Fit, new ToolbarFit([.. ToolbarFolding.Order], [], true))
            .Add(t => t.Workspace, StudioWorkspaces.Editor)
            .Add(t => t.Workspaces, [StudioWorkspaces.Admin, StudioWorkspaces.Editor])
            .Add(t => t.NamedLayouts, names)
            .Add(t => t.CanManageLayouts, manage)
            .Add(t => t.OnSaveLayoutAs, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<string>(this, n => events.Add("save:" + n)))
            .Add(t => t.OnApplyLayout, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<string>(this, n => events.Add("apply:" + n)))
            .Add(t => t.OnDeleteLayout, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<string>(this, n => events.Add("delete:" + n)))
            .Add(t => t.OnOpenLayoutManager, Microsoft.AspNetCore.Components.EventCallback.Factory.Create(this, () => events.Add("manager"))));
        cut.Find("[data-command=layout]").Click();
        return cut;
    }

    [Fact]
    public void The_layout_menu_lists_the_saved_names_and_applies_or_deletes_one()
    {
        var events = new List<string>();
        var cut = Toolbar(["الصباح", "night"], false, events);

        cut.FindAll("[data-layout-name]").Select(r => r.GetAttribute("data-layout-name")).ShouldBe(["الصباح", "night"]);
        cut.Find("[data-layout-name=night] [data-command=apply-layout]").Click();
        cut.Find("[data-command=layout]").Click();
        cut.Find("[data-layout-name=night] [data-command=delete-layout]").Click();

        events.ShouldBe(["apply:night", "delete:night"]);
    }

    [Fact]
    public void Save_layout_as_asks_for_a_name_and_saves_it_under_that_name()
    {
        var events = new List<string>();
        var cut = Toolbar([], false, events);

        cut.Find("[data-command=save-layout-as]").Click();
        cut.Find("[data-command=save-layout-as-confirm]").HasAttribute("disabled").ShouldBeTrue(); // no name yet
        cut.Find("[data-command=layout-name]").Input("مكتبي");
        cut.Find("form").Submit();

        events.ShouldBe(["save:مكتبي"]);
    }

    [Fact]
    public void The_layout_manager_item_is_there_only_with_layouts_manage()
    {
        var without = new List<string>();
        Toolbar([], false, without).FindAll("[data-command=open-layout-manager]").ShouldBeEmpty();

        var events = new List<string>();
        var cut = Toolbar([], true, events);
        cut.Find("[data-command=open-layout-manager]").Click();

        events.ShouldBe(["manager"]);
    }

    // ───────────── the Layout manager ─────────────

    private static ShellContribution[] Catalog() =>
    [
        Contribution("canvas", true), Contribution("properties"),
        Contribution("ai"), Contribution("layouts"),
        Contribution("allviews", true), Contribution("toolbox")
    ];

    [Fact]
    public void The_layout_manager_pane_and_the_all_views_tab_are_not_offered_without_their_permissions()
    {
        var panes = Catalog();
        var admin = new StudioGrants(true, true, true, true, true);
        var designer = new StudioGrants(true, true, true, true, false);
        var noViews = new StudioGrants(true, true, false, true, false);

        Local(StudioWorkspaces.Catalog(StudioWorkspaces.Admin, panes, admin)).ShouldContain("layouts");
        Local(StudioWorkspaces.Catalog(StudioWorkspaces.Admin, panes, admin)).ShouldContain("allviews");
        Local(StudioWorkspaces.Catalog(StudioWorkspaces.Admin, panes, designer)).ShouldNotContain("layouts"); // hidden, not disabled
        Local(StudioWorkspaces.Catalog(StudioWorkspaces.Designer, panes, designer)).ShouldNotContain("layouts");
        Local(StudioWorkspaces.Catalog(StudioWorkspaces.Designer, panes, designer)).ShouldContain("allviews");
        Local(StudioWorkspaces.Catalog(StudioWorkspaces.Designer, panes, noViews)).ShouldNotContain("allviews");
        Local(StudioWorkspaces.Catalog(StudioWorkspaces.Editor, panes, admin)).ShouldNotContain("layouts"); // the plan: Admin only
    }

    private static string[] Local(IEnumerable<PlacedPane> panes) => [.. panes.Select(p => StudioWorkspaces.LocalId(p.Pane.Id))];

    [Fact]
    public void The_two_panes_are_dock_panels_on_the_new_studio_key_with_their_permissions()
    {
        var panels = typeof(StudioSession).Assembly.GetCustomAttributes(typeof(DockPanelAttribute), false).Cast<DockPanelAttribute>().ToList();
        var byId = panels.ToDictionary(a => a.Id);

        byId["allviews"].Document.ShouldBeTrue();
        byId["allviews"].Permissions.ShouldContain("contentdesigner.views");
        byId["allviews"].ForStudio.ShouldBe(StudioKeys.StudioNew);
        byId["layouts"].Permissions.ShouldContain("contentdesigner.layouts.manage");
        byId["layouts"].ForStudio.ShouldBe(StudioKeys.StudioNew); // the classic studio's dock does not get them
        panels.Where(p => p.ForStudio == StudioKeys.Studio).Select(p => p.Id).ShouldNotContain("allviews");
        panels.Where(p => p.ForStudio == StudioKeys.Studio).Select(p => p.Id).ShouldNotContain("layouts");
    }

    private async Task<(IRenderedComponent<LayoutManagerPanel> Cut, List<string> Reloads, StudioSession Session)> ManagerAsync(string workspace = StudioWorkspaces.Editor)
    {
        var session = await SessionAsync();
        var reloads = new List<string>();
        var host = new StudioLayoutHost
        {
            Workspace = workspace,
            CurrentLayout = () => Task.FromResult<string?>(Layout),
            CatalogFor = id => StudioWorkspaces.Catalog(id, Catalog(), new StudioGrants(true, true, true, true, true)),
            Reload = () => { reloads.Add("reload"); return Task.CompletedTask; }
        };
        StudioLayoutHosts.Register(PostId, host);
        var cut = Render<LayoutManagerPanel>(p => p.Add(t => t.Context, Open()));
        cut.WaitForAssertion(() => cut.FindAll(".cd-layoutmgr-ws").Count.ShouldBe(4));
        return (cut, reloads, session);
    }

    [Fact]
    public async Task The_manager_lists_the_four_workspaces_and_says_which_has_a_tenant_default()
    {
        _backend.Defaults["designer"] = (Layout, ["ai"]);
        var (cut, _, session) = await ManagerAsync();
        using var _ = Forget(session);

        cut.FindAll(".cd-layoutmgr-ws").Select(w => w.GetAttribute("data-workspace")).ShouldBe(["admin", "designer", "editor", "writer"], ignoreOrder: true);
        cut.Find("[data-workspace=designer] [data-badge=tenant]").ShouldNotBeNull();
        cut.Find("[data-workspace=designer] [data-badge=has-layout]").ShouldNotBeNull();
        cut.Find("[data-workspace=editor] [data-badge=built-in]").ShouldNotBeNull();
        cut.Find("[data-workspace=designer] input[data-pane=ai]").HasAttribute("checked").ShouldBeFalse(); // switched off by the tenant
        cut.Find("[data-workspace=editor] input[data-pane=canvas]").HasAttribute("disabled").ShouldBeTrue(); // the canvas cannot be hidden
    }

    [Fact]
    public async Task Save_current_layout_writes_the_dock_as_the_default_of_the_current_workspace_only()
    {
        var (cut, reloads, session) = await ManagerAsync(StudioWorkspaces.Editor);
        using var _ = Forget(session);

        cut.Find("[data-workspace=designer] [data-command=save-layout]").HasAttribute("disabled").ShouldBeTrue(); // not the one on screen
        cut.Find("[data-workspace=editor] [data-command=save-layout]").Click();

        cut.WaitForAssertion(() => _backend.Defaults.ShouldContainKey("editor"));
        _backend.Defaults["editor"].Layout.ShouldBe(Layout);
        reloads.Count.ShouldBe(1);
        cut.WaitForAssertion(() => cut.Find("[data-workspace=editor] [data-badge=tenant]").ShouldNotBeNull());
    }

    [Fact]
    public async Task Switching_a_pane_off_and_saving_hides_it_in_that_workspace_and_restore_goes_back_to_the_built_in()
    {
        var (cut, _, session) = await ManagerAsync();
        using var _ = Forget(session);

        cut.Find("[data-workspace=editor] [data-command=save-panes]").HasAttribute("disabled").ShouldBeTrue(); // nothing changed yet
        cut.Find("[data-workspace=editor] input[data-pane=ai]").Change(false);
        cut.Find("[data-workspace=editor] [data-command=save-panes]").Click();

        cut.WaitForAssertion(() => _backend.Defaults.ShouldContainKey("editor"));
        _backend.Defaults["editor"].Hidden.ShouldBe(["ai"]);
        cut.WaitForAssertion(() => cut.Find("[data-workspace=editor] [data-command=restore]").HasAttribute("disabled").ShouldBeFalse());
        cut.Find("[data-workspace=editor] [data-command=restore]").Click();
        cut.WaitForAssertion(() => _backend.Defaults.ShouldNotContainKey("editor"));
        cut.WaitForAssertion(() => cut.Find("[data-workspace=editor] [data-badge=built-in]").ShouldNotBeNull());
    }

    [Fact]
    public async Task A_write_the_server_refuses_is_said_and_changes_nothing()
    {
        var (cut, reloads, session) = await ManagerAsync();
        using var _ = Forget(session);
        _backend.Refuse = true;

        cut.Find("[data-workspace=editor] [data-command=save-layout]").Click();

        cut.WaitForAssertion(() => cut.Find(".cd-layoutmgr__message").ShouldNotBeNull());
        _backend.Defaults.ShouldBeEmpty();
        reloads.ShouldBeEmpty();
    }
}
