using System.Net;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// What the session does with what is pushed on the post's topic (research #23): feed rows that may change the rights make
/// it read them again, and a workflow nudge reads the rights and moves <see cref="StudioSession.WorkflowVersion"/>.
/// </summary>
public class StudioPushTests
{
    private const string Content1 = "11111111-1111-1111-1111-111111111111";

    private sealed class Api : HttpMessageHandler
    {
        public int RightsReads { get; private set; }
        public string RichText { get; set; } = "full";
        public List<object> Events { get; } = [];
        private long _last;

        private object Rights() => new { postId = 7, canArrange = true, canPublish = true, richText = new Dictionary<string, string> { [Content1] = RichText } };

        private object Workspace() => new
        {
            post = new { id = 7, publicId = "pub-7", title = "A post", kind = "post.news", kindVersion = 1, version = 1 },
            contents = new[] { new { contentId = Content1, nodeId = "n-1", fieldKey = "block.heading", stage = "in-progress" } },
            document = new
            {
                kind = "post.news", title = "A post", culture = "en", direction = "ltr", root = new { headline = "A post" },
                contents = new[] { new { id = Content1, nodeId = "n-1", fieldKey = "block.heading", fieldVersion = 1, content = new { text = "Hello" }, style = new { } } }
            },
            kindValues = Array.Empty<object>(),
            fieldStyles = new { },
            design = new
            {
                postId = 7, publicId = "pub-7", kind = "post.news", version = 1,
                draft = StudioJson.ToApi(new DViews(new DView([new DRegion("body", "Section")], [new DPlacement("content:" + Content1, "body", 0)]),
                    DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile)))
            },
            rights = Rights()
        };

        public void Add(string type)
        {
            _last++;
            Events.Add(new { id = _last, type, postId = 7, contentId = Content1, version = 1, by = "someone", at = DateTimeOffset.UtcNow });
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/workspace", StringComparison.Ordinal)) return Task.FromResult(Json(Workspace()));
            if (path.EndsWith("/rights", StringComparison.Ordinal))
            {
                RightsReads++;
                return Task.FromResult(Json(Rights()));
            }
            if (path.EndsWith("/events", StringComparison.Ordinal))
            {
                var events = Events.ToArray();
                Events.Clear();
                return Task.FromResult(Json(new { events, last = _last, more = false }));
            }
            return Task.FromResult(Json(Array.Empty<object>()));
        }

        private static HttpResponseMessage Json(object value) =>
            new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value, StudioJson.Options), System.Text.Encoding.UTF8, "application/json") };
    }

    private sealed class NoDrafts : IDraftStore
    {
        public Task<bool> SaveAsync(string key, StoredDraft draft) => Task.FromResult(true);
        public Task<StoredDraft?> LoadAsync(string key) => Task.FromResult<StoredDraft?>(null);
        public Task RemoveAsync(string key) => Task.CompletedTask;
    }

    private static async Task<StudioSession> Opened(Api api)
    {
        var client = new ContentDesignerClient(new HttpClient(api) { BaseAddress = new Uri("http://localhost/") });
        var session = new StudioSession(7, () => client, e => e.Message, (_, _) => ValueTask.CompletedTask, new NoDrafts(), "editor-1");
        (await session.OpenAsync()).ShouldBeTrue(session.Error ?? "no error");
        return session;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("content.lock-changed")]
    [InlineData("content.assigned")]
    [InlineData("content.state-changed")]
    [InlineData("content.attached")]
    [InlineData("post.changed")]
    [InlineData("post.state-changed")]
    public async Task A_feed_row_that_may_change_the_rights_reads_them_again(string type)
    {
        var api = new Api();
        var session = await Opened(api);
        var reads = api.RightsReads;
        api.RichText = "basic";
        api.Add(type);

        (await session.CatchUpAsync(Ct)).ShouldBeTrue();

        api.RightsReads.ShouldBe(reads + 1);
        session.RichTextOf(Content1).ShouldBe("basic");
    }

    [Fact]
    public async Task A_contents_new_revision_reads_no_rights()
    {
        var api = new Api();
        var session = await Opened(api);
        var reads = api.RightsReads;
        api.Add("content.changed");

        (await session.CatchUpAsync(Ct)).ShouldBeTrue();

        api.RightsReads.ShouldBe(reads);
    }

    [Fact]
    public async Task A_workflow_nudge_reads_the_rights_and_tells_the_workflow_pane()
    {
        var api = new Api();
        var session = await Opened(api);
        var reads = api.RightsReads;
        var version = session.WorkflowVersion;
        var changed = 0;
        session.Changed += () => changed++;

        await session.RefreshPushedAsync(Ct);

        api.RightsReads.ShouldBe(reads + 1);
        session.WorkflowVersion.ShouldBe(version + 1);
        changed.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void The_rows_that_read_the_rights_again_are_named() =>
        StudioSession.RightsRows.ShouldBe(["content.lock-changed", "content.assigned", "content.state-changed", "content.attached",
            "content.detached", "post.changed", "post.state-changed"], ignoreOrder: true);
}
