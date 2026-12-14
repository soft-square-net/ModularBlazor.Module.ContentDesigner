using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.MudTail;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Share.All;
using soft.square.net.Module.ContentDesigner.Panels;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>Gives the whole test run the studio's icons as MudTail would hand them out (<c>getIconSvg</c> at 24 px).</summary>
internal static class IconSetup
{
    internal static string Svg(string name, string inner = "") =>
        $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"24\" height=\"24\" viewBox=\"0 0 24 24\" data-icon=\"{name}\">{inner}</svg>";

    internal static Dictionary<string, string> All() =>
        LucideIcons.ExtraMarkup.ToDictionary(e => e.Key, e => Svg(e.Key, e.Value));

    [ModuleInitializer]
    internal static void Init() => LucideIcons.Reset(All());
}

/// <summary>
/// S2, Lucide icons: every pane and command draws MudTail's icon for a real Lucide name, an unknown name gets the neutral
/// default, the alignment icons swap right to left, and the local StudioIcons is gone.
/// </summary>
public sealed class LucideIconsTests : BunitContext
{
    private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;

    protected override ValueTask DisposeAsyncCore()
    {
        CultureInfo.CurrentUICulture = _culture;
        return base.DisposeAsyncCore();
    }

    private static IEnumerable<DockPanelAttribute> Panes() =>
        typeof(LucideIcons).Assembly.GetCustomAttributes<DockPanelAttribute>().Where(p => p.ForStudio.StartsWith("contentdesigner", StringComparison.Ordinal));

    [Fact]
    public void No_pane_is_without_an_icon_and_each_pane_draws_its_own_not_the_default()
    {
        var panes = Panes().ToList();
        panes.Count.ShouldBeGreaterThan(10);
        foreach (var pane in panes)
        {
            pane.Icon.ShouldNotBeNullOrWhiteSpace($"pane {pane.Id}");
            LucideIcons.Svg(pane.Icon).ShouldContain($"data-icon=\"{pane.Icon}\"", customMessage: $"pane {pane.Id} draws {pane.Icon}");
        }
    }

    [Theory]
    [InlineData("designer", "layout-template")]
    [InlineData("output", "file-code-2")]
    [InlineData("templates", "library")]
    [InlineData("contents", "layers")]
    [InlineData("structure", "list-tree")]
    [InlineData("workflow", "workflow")]
    [InlineData("history", "history")]
    [InlineData("jsonld", "braces")]
    [InlineData("problems", "circle-alert")]
    [InlineData("activity", "activity")]
    [InlineData("properties", "sliders-horizontal")]
    [InlineData("toolbox", "shapes")]
    public void Panes_use_the_names_of_the_icon_table(string pane, string icon) =>
        Panes().Single(p => p.Id == pane).Icon.ShouldBe(icon);

    [Fact]
    public void Every_icon_the_studio_names_in_markup_is_one_it_registers()
    {
        var used = Sources().SelectMany(s => Regex.Matches(File.ReadAllText(s), "(?:Icon|Svg)\\(\"([a-z0-9-]+)\"").Select(m => m.Groups[1].Value))
            .Concat(Panes().Select(p => p.Icon)).Concat(["x", "bold", "eraser", "ellipsis", "eye", "eye-off", "align-left", "align-center", "align-right", "arrow-left"])
            .Distinct().ToList();
        used.Count.ShouldBeGreaterThan(20);
        foreach (var name in used) LucideIcons.ExtraMarkup.ShouldContainKey(name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-an-icon")]
    public void An_unknown_icon_gets_the_neutral_default(string? name) =>
        LucideIcons.Svg(name).ShouldContain($"data-icon=\"{LucideIcons.Default}\"");

    [Fact]
    public void The_size_is_the_askers()
    {
        var svg = LucideIcons.Svg("layers", 12);
        svg.ShouldContain("width=\"12\" height=\"12\"");
        svg.ShouldNotContain("width=\"24\"");
    }

    [Theory]
    [InlineData("start", true, "align-right")]
    [InlineData("end", true, "align-left")]
    [InlineData("start", false, "align-left")]
    [InlineData("end", false, "align-right")]
    [InlineData("center", true, "align-center")]
    [InlineData("center", false, "align-center")]
    public void The_alignment_icons_swap_right_to_left(string value, bool rtl, string icon) => LucideIcons.Align(value, rtl).ShouldBe(icon);

    // ---- the canvas toolbar ----

    private const int PostId = 9417;

    private IRenderedComponent<CanvasToolbar> Toolbar(string culture, string part = "prop:headline")
    {
        CultureInfo.CurrentUICulture = new CultureInfo(culture);
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IModuleDialogs>(new NoDialogs());
        Services.AddSingleton(sp => new MudTailRuntime(sp.GetRequiredService<IJSRuntime>()));
        var client = new ContentDesignerClient(new HttpClient(new NoApi()) { BaseAddress = new Uri("http://localhost/") });
        var session = new StudioSession(PostId, () => client, e => e.Message, (_, _) => ValueTask.CompletedTask);
        var view = new DView([new DRegion("body", "Section")], [new DPlacement(part, "body", 0)]);
        session.TakeDesign(new PostDesignDto { PostId = PostId, Version = 1, Draft = StudioJson.ToApi(new DViews(view, DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile))) }, clearHistory: true);
        session.Select(part);
        return Render<CanvasToolbar>(p => p.Add(t => t.Session, session));
    }

    [Fact]
    public void Words_get_the_text_choices_and_a_picture_does_not()
    {
        var words = Toolbar("en");
        words.FindAll("[data-token]").Select(e => e.GetAttribute("data-token")!).ShouldContain("size");
        words.FindAll("[aria-label='Bold (the whole item)']").ShouldNotBeEmpty();
    }

    [Fact]
    public void A_picture_is_offered_only_what_fits_a_picture_and_every_control_is_named()
    {
        var picture = Toolbar("en", "prop:image");

        picture.FindAll("[data-token]").Select(e => e.GetAttribute("data-token")!).ShouldBe(["width", "spacing", "background"]);
        picture.FindAll("[aria-label='Bold (the whole item)']").ShouldBeEmpty();
        picture.FindAll(".cd-ctb button").ShouldAllBe(b => !string.IsNullOrWhiteSpace(b.GetAttribute("title")) && b.TextContent.Trim().Length == 0);
    }

    private sealed class NoDialogs : IModuleDialogs
    {
        public Task<DialogResult> ShowAsync(string dialogId, object? parameters = null, DialogOptions? options = null, CancellationToken cancellationToken = default) => Task.FromResult(DialogResult.Cancel());
        public bool IsAvailable(string dialogId) => false;
        public IReadOnlyList<ModuleDialogInfo> FindProviders(string capability) => [];
    }

    private sealed class NoApi : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }

    private static List<string> Icons(IRenderedComponent<CanvasToolbar> cut) =>
        [.. cut.FindAll(".cd-ctb__btn svg").Select(s => s.GetAttribute("data-icon")!)];

    [Fact]
    public void The_canvas_toolbar_draws_icons_not_glyphs_and_in_arabic_the_start_is_the_right()
    {
        var cut = Toolbar("ar");

        var icons = Icons(cut);
        icons.ShouldContain("bold");
        icons.ShouldContain("eye");
        icons.ShouldContain("eraser");
        icons.ShouldContain("ellipsis");
        icons.Where(i => i.StartsWith("align-", StringComparison.Ordinal)).ToList().ShouldBe(["align-right", "align-center", "align-left"]); // start, center, end
        foreach (var glyph in new[] { "⇤", "⇥", "◉", "◌", "↺", "⋯", "×" }) cut.Markup.ShouldNotContain(glyph);
        cut.Markup.ShouldNotContain("<b>B</b>");
    }

    [Fact]
    public void In_English_the_start_is_the_left()
    {
        var cut = Toolbar("en");

        Icons(cut).Where(i => i.StartsWith("align-", StringComparison.Ordinal)).ToList().ShouldBe(["align-left", "align-center", "align-right"]);
    }

    // ---- MudTail's side: registered once, only what is missing; unknown names are not drawn from MudTail ----

    private sealed class FakeMudTail(HashSet<string> known) : IJSRuntime, IJSObjectReference
    {
        public List<string> Registered { get; } = [];
        public int RegisterCalls { get; private set; }

        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => new((T)Answer(identifier, args ?? []));
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<T>(identifier, args);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private object Answer(string identifier, object?[] args)
        {
            switch (identifier)
            {
                case "moduleHost.isActive": return true;
                case "moduleHost.get": return this;
                case "hasIcon": return known.Contains((string)args[0]!);
                case "getIconSvg": return IconSetup.Svg((string)args[0]!);
                case "registerIcons":
                    RegisterCalls++;
                    foreach (var name in ((Dictionary<string, string>)args[0]!).Keys) { Registered.Add(name); known.Add(name); }
                    return null!;
                default: throw new InvalidOperationException(identifier);
            }
        }
    }

    [Fact]
    public async Task The_icons_MudTail_lacks_are_registered_once_and_an_unknown_pane_icon_gets_the_default()
    {
        var cache = new IconCache();
        var mudTail = new FakeMudTail(["eye", "layers", "palette"]);
        var runtime = new MudTailRuntime(mudTail);

        await cache.EnsureAsync(runtime, ["some-other-modules-icon", "layers"]);
        await cache.EnsureAsync(runtime, ["some-other-modules-icon"]);

        mudTail.RegisterCalls.ShouldBe(1);
        mudTail.Registered.ShouldNotContain("eye"); // MudTail has it: not replaced
        mudTail.Registered.ShouldContain("list-tree");
        mudTail.Registered.Count.ShouldBe(LucideIcons.ExtraMarkup.Count - 3);
        cache.Svg("list-tree", 16).ShouldContain("data-icon=\"list-tree\"");
        cache.Svg("some-other-modules-icon", 16).ShouldContain($"data-icon=\"{LucideIcons.Default}\"");
    }

    [Fact]
    public async Task Without_MudTail_nothing_is_fetched_and_nothing_throws()
    {
        var cache = new IconCache();
        var runtime = new MudTailRuntime(new NoMudTail());

        await cache.EnsureAsync(runtime, ["layers"]);

        cache.Svg("layers", 16).ShouldBe("");
    }

    private sealed class NoMudTail : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => new((T)(object)false);
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<T>(identifier, args);
    }

    // ---- the local copy is gone ----

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !dir.GetFiles("*.slnx").Any()) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("the repository root was not found");
    }

    private static IEnumerable<string> Sources() =>
        Directory.EnumerateFiles(Path.Combine(Root(), "src", "Module.ContentDesigner"), "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".razor", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal)) && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    [Fact]
    public void StudioIcons_is_gone_and_nothing_names_it()
    {
        File.Exists(Path.Combine(Root(), "src", "Module.ContentDesigner", "Studio", "StudioIcons.cs")).ShouldBeFalse();
        foreach (var source in Sources().Concat(Directory.EnumerateFiles(Path.Combine(Root(), "tests"), "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.EndsWith("LucideIconsTests.cs", StringComparison.Ordinal))))
            File.ReadAllText(source).ShouldNotContain("StudioIcons", customMessage: source);
    }

    [Fact]
    public void Back_to_designs_and_the_arrows_are_mirrored_right_to_left()
    {
        var studio = File.ReadAllText(Path.Combine(Root(), "src", "Module.ContentDesigner", "Pages", "Studio.razor"));
        studio.ShouldContain("<span class=\"cd-flip\">@Icon(\"arrow-left\")</span>");
        File.ReadAllText(Path.Combine(Root(), "src", "Module.ContentDesigner", "wwwroot", "contentdesigner.css")).ShouldContain("[dir=\"rtl\"] .cd-flip { transform: scaleX(-1); }");
    }
}
