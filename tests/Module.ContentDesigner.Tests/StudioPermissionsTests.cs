using System.Globalization;
using System.Net;
using System.Reflection;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.MudTail;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Share.All;
using soft.square.net.Module.ContentDesigner.Panels;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// The new studio permissions in the Studio's commands (new studio layout plan, S1): the view commands need
/// <c>contentdesigner.views</c>, adding and removing blocks needs <c>structure</c>, and the Output, Formats and JSON-LD
/// panes need <c>source</c>. The studio knows them from the post's rights; the server checks every one again.
/// </summary>
public sealed class StudioPermissionsTests : BunitContext
{
    private const int PostId = 9418;
    private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;
    private readonly List<string> _toasts = [];

    public StudioPermissionsTests()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("ar");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IHttpClientFactory>(new Rights(null));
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

    private static ContributionContext Open() =>
        new("contentdesigner.pane", StudioKeys.Post, PostId.ToString(CultureInfo.InvariantCulture));

    private sealed class Rights(string? json) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false) { BaseAddress = new Uri("http://localhost/") };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(json is not null && request.RequestUri!.AbsolutePath == $"/api/contentdesigner/posts/{PostId}/rights"
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private static DView Own(params string[] parts) => new(
        [new DRegion("body", "Section")], [.. parts.Select((p, i) => new DPlacement(p, "body", i))], Mode: DView.Own);

    private static DViews Sample() => new(Own("prop:headline", "content:a"), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile));

    private async Task<StudioSession> SessionWithAsync(string? rights)
    {
        var client = new ContentDesignerClient(new Rights(rights).CreateClient(""));
        var session = new StudioSession(PostId, () => client, e => e.Message, (message, _) => { _toasts.Add(message); return ValueTask.CompletedTask; });
        session.TakeDesign(new PostDesignDto { PostId = PostId, Version = 1, Draft = StudioJson.ToApi(Sample()) }, clearHistory: true);
        if (rights is not null) await session.VerifyRightsAsync(Xunit.TestContext.Current.CancellationToken);
        return session;
    }

    private static string RightsJson(bool? structure = true, bool? views = true, bool? source = true) =>
        $$"""
        { "postId": {{PostId}}, "canArrange": true, "canPublish": false{{Flag("canStructure", structure)}}{{Flag("canViews", views)}}{{Flag("canSource", source)}} }
        """;

    private static string Flag(string name, bool? value) => value is null ? "" : $", \"{name}\": {(value.Value ? "true" : "false")}";

    // ───────────── what the studio knows ─────────────

    [Fact]
    public async Task The_studio_reads_the_new_rights_from_the_post_rights()
    {
        var all = await SessionWithAsync(RightsJson());
        all.CanStructure.ShouldBeTrue();
        all.CanViews.ShouldBeTrue();
        all.CanSource.ShouldBeTrue();

        var none = await SessionWithAsync(RightsJson(structure: false, views: false, source: false));
        none.CanStructure.ShouldBeFalse();
        none.CanViews.ShouldBeFalse();
        none.CanSource.ShouldBeFalse();
    }

    [Fact]
    public async Task An_older_server_that_says_nothing_leaves_every_command_on()
    {
        var session = await SessionWithAsync(RightsJson(null, null, null));

        session.CanStructure.ShouldBeTrue();
        session.CanViews.ShouldBeTrue();
        session.CanSource.ShouldBeTrue();
        (await SessionWithAsync(null)).CanViews.ShouldBeTrue(); // the rights not read yet
    }

    // ───────────── the view commands (V4) need views ─────────────

    private IRenderedComponent<ViewTabs> Tabs(StudioSession session)
    {
        CultureInfo.CurrentUICulture = new CultureInfo("ar");
        var cut = Render<ViewTabs>(p => p.Add(t => t.Session, session));
        cut.WaitForAssertion(() => cut.FindAll(".cd-views__tab").Count.ShouldBe(4));
        return cut;
    }

    private static void OpenMenu(IRenderedComponent<ViewTabs> cut, string view) =>
        cut.FindAll(".cd-views__item").Single(i => i.QuerySelector(".cd-views__tab")!.GetAttribute("data-view") == view)
            .QuerySelector(".cd-views__more")!.Click();

    [Fact]
    public async Task The_view_commands_are_off_without_the_views_permission()
    {
        var cut = Tabs(await SessionWithAsync(RightsJson(views: false)));

        OpenMenu(cut, Views.Tablet);

        var commands = cut.FindAll(".cd-views__command");
        commands.Count.ShouldBeGreaterThan(0);
        commands.ShouldAllBe(c => c.HasAttribute("disabled"));
    }

    [Fact]
    public async Task The_view_commands_are_on_with_the_views_permission()
    {
        var cut = Tabs(await SessionWithAsync(RightsJson(views: true)));

        OpenMenu(cut, Views.Tablet);

        cut.FindAll(".cd-views__command").ShouldAllBe(c => !c.HasAttribute("disabled"));
    }

    [Fact]
    public async Task A_fork_without_views_is_not_even_asked_of_the_server()
    {
        var session = await SessionWithAsync(RightsJson(views: false));

        (await session.ForkViewAsync(Views.Tablet)).ShouldBeFalse();
        (await session.LinkViewAsync(Views.Desktop, Views.Mobile)).ShouldBeFalse();
        (await session.ResyncViewAsync(Views.Desktop, null)).ShouldBeFalse();
    }

    // ───────────── blocks and regions need structure ─────────────

    [Fact]
    public async Task Adding_a_block_from_the_palette_is_refused_without_structure()
    {
        var session = await SessionWithAsync(RightsJson(structure: false));

        var done = await session.DropAsync(new CanvasDrop("new", null, "region:Section", null, null));

        done.ShouldBeFalse();
        session.Dirty.ShouldBeFalse();
        _toasts.ShouldContain("لا يجوز لك إضافة الكتل أو إزالتها هنا (contentdesigner.structure).");
        session.StructureRefused().ShouldBeTrue();
    }

    [Fact]
    public async Task Moving_what_is_already_placed_is_still_arranging()
    {
        var session = await SessionWithAsync(RightsJson(structure: false));

        // A drag of an existing block carries no palette key: it is not an add, so structure is not asked.
        await session.DropAsync(new CanvasDrop("move", "content:a", null, "prop:headline", "before"));

        _toasts.ShouldNotContain(t => t.Contains("contentdesigner.structure"));
    }

    [Fact]
    public async Task The_palette_adds_a_region_with_structure()
    {
        var session = await SessionWithAsync(RightsJson(structure: true));

        session.StructureRefused().ShouldBeFalse();
        await session.DropAsync(new CanvasDrop("new", null, "region:Section", null, null));
        _toasts.ShouldNotContain(t => t.Contains("contentdesigner.structure"));
    }

    [Fact]
    public async Task The_toolbox_says_why_it_adds_nothing()
    {
        var session = await SessionWithAsync(RightsJson(structure: false));
        StudioSessions.Add(session);
        using var _ = new Cleanup(() => StudioSessions.Remove(session));
        var cut = Render<ToolboxPanel>(p => p.Add(t => t.Context, Open()));

        cut.WaitForAssertion(() => cut.Markup.ShouldContain("لا يجوز لك إضافة الكتل أو إزالتها هنا"));
    }

    private sealed class Cleanup(Action action) : IDisposable { public void Dispose() => action(); }

    // ───────────── the panes need source ─────────────

    [Fact]
    public async Task The_output_panes_say_so_without_source()
    {
        var session = await SessionWithAsync(RightsJson(source: false));
        StudioSessions.Add(session);
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo("ar");
            Render<OutputPanel>(p => p.Add(t => t.Context, Open())).Markup.ShouldContain("لا يجوز لك الاطلاع على المخرجات المولَّدة");
            Render<JsonLdPanel>(p => p.Add(t => t.Context, Open())).Markup.ShouldContain("لا يجوز لك الاطلاع على المخرجات المولَّدة");
            Render<FormatsPanel>(p => p.Add(t => t.Context, Open())).Markup.ShouldContain("لا يجوز لك الاطلاع على المخرجات المولَّدة");
        }
        finally { StudioSessions.Remove(session); }
    }

    [Fact]
    public async Task The_output_panes_show_their_content_with_source()
    {
        var session = await SessionWithAsync(RightsJson(source: true));
        StudioSessions.Add(session);
        try
        {
            Render<JsonLdPanel>(p => p.Add(t => t.Context, Open())).Markup.ShouldNotContain("لا يجوز لك الاطلاع على المخرجات المولَّدة");
        }
        finally { StudioSessions.Remove(session); }
    }

    [Fact]
    public void The_output_panes_are_dock_panels_that_name_the_source_permission()
    {
        var panels = typeof(StudioSession).Assembly.GetCustomAttributes<DockPanelAttribute>().ToDictionary(a => a.Id);

        foreach (var id in new[] { "output", "formats", "jsonld" })
        {
            panels[id].Permissions.ShouldContain("contentdesigner.source");
            // The shell knows names, not what implies them: a reader (who has source by implication) keeps the pane.
            panels[id].Permissions.ShouldContain("contentdesigner.read");
        }
        foreach (var id in new[] { "canvas", "designer", "contents", "structure", "templates" })
            if (panels.TryGetValue(id, out var panel)) panel.Permissions.ShouldNotContain("contentdesigner.source");
    }
}
