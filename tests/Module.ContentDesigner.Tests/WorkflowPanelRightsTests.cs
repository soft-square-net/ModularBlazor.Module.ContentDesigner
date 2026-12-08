using System.Net;
using System.Text;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.MudTail;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Module.ContentDesigner.Panels;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// The Workflow pane asks NewsRoom for the post's project only once the studio's rights are in: they carry the publish
/// gate, which says when the deployment has no NewsRoom. Before this the pane read on its first render, before the rights
/// came, and every studio load without NewsRoom made a projects call that got a 404.
/// </summary>
public sealed class WorkflowPanelRightsTests : BunitContext
{
    private const int Post = 9071;

    /// <summary>The gateway: the post's rights (held until a test lets them come), and 404 for everything else.</summary>
    private sealed class Gateway : HttpMessageHandler, IHttpClientFactory
    {
        public List<string> Asked { get; } = [];
        public string? GateStatus { get; set; }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false) { BaseAddress = new Uri("http://gateway.localhost/") };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.PathAndQuery.TrimStart('/');
            lock (Asked) Asked.Add(url);
            if (url == $"api/contentdesigner/posts/{Post}/rights")
            {
                var rights = new
                {
                    postId = Post, canArrange = true, canPublish = true,
                    publishing = new { allows = true, status = GateStatus }
                };
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(rights, JsonSerializerOptions.Web), Encoding.UTF8, "application/json")
                });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("") });
        }

        public bool AskedNewsRoom
        {
            get { lock (Asked) return Asked.Any(u => u.StartsWith("api/newsroom/", StringComparison.Ordinal)); }
        }

        public bool AskedContent
        {
            get { lock (Asked) return Asked.Contains(WorkflowReader.PostUrl(Post)); }
        }
    }

    private readonly Gateway _gateway = new();
    private readonly StudioSession _session;

    public WorkflowPanelRightsTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IHttpClientFactory>(_gateway);
        Services.AddSingleton<IPageContext>(new Context());
        Services.AddSingleton(sp => new MudTailRuntime(sp.GetRequiredService<Microsoft.JSInterop.IJSRuntime>()));
        _session = new StudioSession(Post, () => new ContentDesignerClient(_gateway.CreateClient("")), e => e.Message,
            (_, _) => ValueTask.CompletedTask);
        StudioSessions.Add(_session);
    }

    protected override ValueTask DisposeAsyncCore()
    {
        StudioSessions.Remove(_session);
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

    private IRenderedComponent<WorkflowPanel> Pane() => Render<WorkflowPanel>(p => p.Add(w => w.Context,
        new ContributionContext("contentdesigner.workflow", StudioKeys.Post, Post.ToString(System.Globalization.CultureInfo.InvariantCulture))));

    [Fact]
    public async Task Without_NewsRoom_the_pane_waits_for_the_rights_and_never_asks_NewsRoom()
    {
        _gateway.GateStatus = WorkflowPanel.NoNewsRoom;
        var pane = Pane();

        // The studio is still opening: the rights are not in, so the pane asks nobody yet.
        _session.RightsKnown.ShouldBeFalse();
        _gateway.AskedContent.ShouldBeFalse();
        _gateway.AskedNewsRoom.ShouldBeFalse();

        await _session.VerifyRightsAsync(Xunit.TestContext.Current.CancellationToken);

        pane.WaitForAssertion(() => _gateway.AskedContent.ShouldBeTrue());
        _gateway.AskedNewsRoom.ShouldBeFalse();
        lock (_gateway.Asked) _gateway.Asked.IndexOf($"api/contentdesigner/posts/{Post}/rights")
            .ShouldBeLessThan(_gateway.Asked.IndexOf(WorkflowReader.PostUrl(Post)));
    }

    [Fact]
    public async Task With_NewsRoom_the_project_is_asked_for_once_the_rights_are_in()
    {
        _gateway.GateStatus = "allowed";
        var pane = Pane();
        _gateway.AskedNewsRoom.ShouldBeFalse();

        await _session.VerifyRightsAsync(Xunit.TestContext.Current.CancellationToken);

        pane.WaitForAssertion(() =>
        {
            lock (_gateway.Asked) _gateway.Asked.ShouldContain(WorkflowReader.ProjectsUrl(Post));
        });
    }
}
