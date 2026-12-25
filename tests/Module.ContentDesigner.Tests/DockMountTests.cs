using System.Net;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using NSubstitute;
using soft.square.net.Module.ContentDesigner.Panels;
using soft.square.net.Share.All;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.MudTail;
using soft.square.net.ModularBlazor.Abstractions.Shell;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// The classic studio's docks (the page's, and the Designer's inside it) are made one at a time: a module's panes that
/// arrive while a dock is still being made must not leave a second one in the same host (every pane twice).
/// </summary>
public sealed class DockMountTests : BunitContext
{
    private readonly SlowDocks _js = new();
    private readonly Panes _panes = new();

    public DockMountTests()
    {
        Services.AddSingleton<IJSRuntime>(_js);
        Services.AddSingleton(new MudTailRuntime(_js));
        Services.AddSingleton<IStudioPanels>(_panes);
        Services.AddSingleton(Substitute.For<IPageContext>());
        Services.AddSingleton(Substitute.For<IStudioHandles>());
        Services.AddSingleton(Substitute.For<IModuleDialogs>());
        var clients = Substitute.For<IHttpClientFactory>();
        clients.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(new NothingThere()) { BaseAddress = new Uri("http://localhost/") });
        Services.AddSingleton(clients);
    }

    private IRenderedComponent<IComponent> Open(string which) => which == "page"
        ? Render<Pages.Studio>(p => p.Add(s => s.PostId, 9))
        : Render<DesignerPanel>();

    [Theory]
    [InlineData("page")]
    [InlineData("designer")]
    public async Task Panes_that_arrive_while_the_dock_is_being_made_leave_one_dock(string which)
    {
        var cut = Open(which);
        cut.WaitForAssertion(() => _js.Asked.ShouldBe(1));

        await cut.InvokeAsync(() => _panes.Change("one"));                // the same panes again
        await cut.InvokeAsync(() => _panes.Change("one", "two"));         // and one more
        await cut.InvokeAsync(_js.Finish);

        cut.WaitForAssertion(() =>
        {
            _js.Pending.ShouldBe(0);
            _js.Live.ShouldBe(1);
            _js.LastPanes.ShouldBe(2); // the dock that stays has the panes as they are now
        });
    }

    [Theory]
    [InlineData("page")]
    [InlineData("designer")]
    public async Task Leaving_while_the_dock_is_being_made_leaves_none(string which)
    {
        var cut = Open(which);
        cut.WaitForAssertion(() => _js.Asked.ShouldBe(1));

        await DisposeComponentsAsync();
        _js.Finish();

        SpinWait.SpinUntil(() => _js.Pending == 0 && _js.Live == 0, TimeSpan.FromSeconds(5)).ShouldBeTrue();
    }

    private sealed class Panes : IStudioPanels
    {
        private string[] _ids = ["one"];

        public IReadOnlyList<ShellContribution> For(string studio, IEnumerable<string>? contextKeys = null) =>
            [.. _ids.Select(id => new ShellContribution("Test:" + id, "studio-panel", id, "Test." + id))];

        public ShellContribution? Find(string id) => null;
        public event Action? Changed;

        public void Change(params string[] ids)
        {
            _ids = ids;
            Changed?.Invoke();
        }
    }

    private sealed class NothingThere : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    /// <summary>MudTail in a browser whose docks take a while: each <c>create</c> waits for <see cref="Finish"/>, the later ones do not.</summary>
    private sealed class SlowDocks : IJSRuntime, IJSObjectReference
    {
        private readonly TaskCompletionSource _ready = new();
        private int _live, _pending, _asked;

        public int Asked => Volatile.Read(ref _asked);
        public int Pending => Volatile.Read(ref _pending);
        public int Live => Volatile.Read(ref _live);
        public int LastPanes { get; private set; }

        public void Finish() => _ready.TrySetResult();

        public async ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args)
        {
            switch (identifier)
            {
                case "moduleHost.isActive": return (T)(object)true;
                case "moduleHost.get": return (T)(object)this;
                case "create" when args is ["dock", ..]:
                    Interlocked.Increment(ref _asked);
                    Interlocked.Increment(ref _pending);
                    await _ready.Task;
                    LastPanes = JsonSerializer.SerializeToElement(args[2]).GetProperty("definitions").GetArrayLength();
                    Interlocked.Increment(ref _live);
                    Interlocked.Decrement(ref _pending);
                    return (T)(object)new Dock(this);
                default: return default!;
            }
        }

        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<T>(identifier, args);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private sealed class Dock(SlowDocks owner) : IJSObjectReference
        {
            public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args)
            {
                if (identifier == "dispose") Interlocked.Decrement(ref owner._live);
                return new(default(T)!);
            }

            public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<T>(identifier, args);
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
