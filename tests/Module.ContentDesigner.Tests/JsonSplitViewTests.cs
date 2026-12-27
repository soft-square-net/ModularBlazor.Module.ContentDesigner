using System.Globalization;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using NSubstitute;
using soft.square.net.Module.ContentDesigner.Panels;
using soft.square.net.ModularBlazor.Abstractions.MudTail;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// JSON as code beside the MudTail json-diagram viewer: the plugin is installed first, the viewer follows the text, a
/// picked node is sent on to the code view, and a missing plugin leaves the code with a message.
/// </summary>
public sealed class JsonSplitViewTests : BunitContext
{
    private readonly Js _js = new();

    public JsonSplitViewTests()
    {
        Services.AddSingleton<IJSRuntime>(_js);
        Services.AddSingleton(new MudTailRuntime(_js));
    }

    [Fact]
    public async Task Installs_the_plugin_then_creates_the_viewer_beside_the_code()
    {
        var cut = Render<JsonSplitView>(p => p.Add(s => s.Text, "{\"a\":1}").Add(s => s.Label, "JSON-LD"));
        cut.WaitForAssertion(() => _js.Created.ShouldBe(["monaco", "json-diagram"], ignoreOrder: true));

        _js.Calls.IndexOf("ensurePlugin:json-diagram").ShouldBeLessThan(_js.Calls.IndexOf("create:json-diagram"));
        cut.FindAll(".cd-jsonsplit-code[dir=ltr]").Count.ShouldBe(1);       // the code stays left to right
        cut.Find(".cd-jsonsplit-diagram").HasAttribute("hidden").ShouldBeFalse();
        await cut.Instance.DisposeAsync();
    }

    [Fact]
    public void A_new_text_goes_to_the_viewer()
    {
        var cut = Render<JsonSplitView>(p => p.Add(s => s.Text, "{\"a\":1}"));
        cut.WaitForAssertion(() => _js.Created.Count.ShouldBe(2));

        cut.Render(p => p.Add(s => s.Text, "{\"b\":2}"));
        cut.WaitForAssertion(() => _js.Viewer.Calls.ShouldContain("setData:{\"b\":2}"));
    }

    [Fact]
    public async Task A_picked_node_is_sent_to_the_code_view()
    {
        var cut = Render<JsonSplitView>(p => p.Add(s => s.Text, "{\"a\":[1]}"));
        cut.WaitForAssertion(() => _js.Created.Count.ShouldBe(2));

        await cut.InvokeAsync(() => cut.Instance.OnMudEvent("select", System.Text.Json.JsonDocument.Parse("{\"path\":\"$.a[0]\"}").RootElement));
        _js.Calls.ShouldContain("contentDesigner.jsonDiagram.jump:$.a[0]");

        await cut.InvokeAsync(() => cut.Instance.OnMudEvent("toggle", System.Text.Json.JsonDocument.Parse("{}").RootElement));
        _js.Calls.Count(c => c.StartsWith("contentDesigner.jsonDiagram.jump", StringComparison.Ordinal)).ShouldBe(1);
    }

    [Fact]
    public void Without_the_plugin_the_code_stays_with_a_message()
    {
        _js.NoPlugin = true;
        var cut = Render<JsonSplitView>(p => p.Add(s => s.Text, "{}"));
        cut.WaitForAssertion(() => cut.Find(".cd-warn").TextContent.ShouldContain("could not be loaded"));
        cut.Find(".cd-jsonsplit-diagram").HasAttribute("hidden").ShouldBeTrue();
        _js.Created.ShouldBe(["monaco"]);
    }

    [Fact]
    public void Switching_to_the_diagram_hides_the_code_and_back()
    {
        var cut = Render<JsonSplitView>(p => p.Add(s => s.Text, "{}"));
        cut.WaitForAssertion(() => _js.Created.Count.ShouldBe(2));
        cut.FindAll(".cd-jsonsplit-bar button").Count.ShouldBe(3);

        cut.FindAll(".cd-jsonsplit-bar button")[2].Click();
        cut.Find(".cd-jsonsplit-code").HasAttribute("hidden").ShouldBeTrue();
        cut.FindAll(".cd-jsonsplit-bar button")[0].Click();
        cut.Find(".cd-jsonsplit-diagram").HasAttribute("hidden").ShouldBeTrue();
        cut.Find(".cd-jsonsplit-code").HasAttribute("hidden").ShouldBeFalse();
    }

    [Fact]
    public void The_buttons_speak_Arabic()
    {
        var before = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo("ar");
        try
        {
            var cut = Render<JsonSplitView>(p => p.Add(s => s.Text, "{}"));
            cut.FindAll(".cd-jsonsplit-bar button").Select(b => b.TextContent).ShouldBe(["الشيفرة", "الاثنان", "المخطط"]);
        }
        finally { CultureInfo.CurrentUICulture = before; }
    }

    /// <summary>UI.MudTail's runtime and the handles it makes, written down.</summary>
    private sealed class Js : IJSRuntime
    {
        public List<string> Calls { get; } = [];
        public List<string> Created { get; } = [];
        public bool NoPlugin { get; set; }
        public Handle Viewer { get; } = new();
        private readonly Handle _runtime;
        private readonly Handle _code = new();

        public Js() => _runtime = new Handle(this);

        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args)
        {
            switch (identifier)
            {
                case "moduleHost.isActive": return new((T)(object)true);
                case "moduleHost.get": return new((T)(object)_runtime);
                case "contentDesigner.jsonDiagram.jump":
                    Calls.Add($"{identifier}:{args![2]}");
                    return new((T)(object)true);
                default: return new(default(T)!);
            }
        }

        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<T>(identifier, args);

        public Handle Make(string name) => name == "json-diagram" ? Viewer : _code;

        public sealed class Handle : IJSObjectReference
        {
            private readonly Js? _owner;
            public List<string> Calls { get; } = [];
            public Handle(Js? owner = null) => _owner = owner;

            public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args)
            {
                if (_owner is null)
                {
                    Calls.Add(identifier == "setData" ? $"setData:{args![0]}" : identifier);
                    return new(default(T)!);
                }
                switch (identifier)
                {
                    case "ensurePlugin":
                        if (_owner.NoPlugin) throw new JSException("UI.MudTail has no plugin \"json-diagram\".");
                        _owner.Calls.Add($"ensurePlugin:{args![0]}");
                        break;
                    case "create":
                        var name = (string)args![0]!;
                        _owner.Created.Add(name);
                        _owner.Calls.Add($"create:{name}");
                        return new((T)(object)_owner.Make(name));
                }
                return new(default(T)!);
            }

            public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<T>(identifier, args);
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
