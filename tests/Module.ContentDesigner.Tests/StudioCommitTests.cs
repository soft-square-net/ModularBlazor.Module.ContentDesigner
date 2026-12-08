using System.Net;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// The studio tells other modules (<see cref="IStudioCommits"/>) when the open post is saved, published or unpublished:
/// only after the server accepted it, with the user, the version and what was committed.
/// </summary>
public class StudioCommitTests
{
    private const string ContentId = "11111111-1111-1111-1111-111111111111";

    private static DViews Starting { get; } = new(
        new DView([new DRegion("body", "Section")], [new DPlacement("content:a", "body", 0)]),
        DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile));

    /// <summary>The module's API: one design that saves, publishes and unpublishes, and a content whose values save.</summary>
    private sealed class Api : HttpMessageHandler
    {
        public int Version { get; set; } = 3;
        public int PostVersion { get; set; } = 1;
        public bool Published { get; set; }
        public bool Refuse { get; set; }
        public int Checks { get; private set; }

        private object Design() => new
        {
            postId = 7, publicId = "pub-7", kind = "post.news", version = Version, draft = StudioJson.ToApi(Starting),
            published = Published
                ? new { designVersion = Version, views = StudioJson.ToApi(Starting), kindVersion = 1, pins = new { }, publishedBy = "u", publishedAt = DateTimeOffset.UnixEpoch }
                : null
        };

        private object Workspace() => new
        {
            post = new { id = 7, publicId = "pub-7", title = "A post", kind = "post.news", kindVersion = 1, version = PostVersion },
            contents = new[] { new { contentId = ContentId, nodeId = "n-1", fieldKey = "block.paragraph", stage = "accepted" } },
            document = new { kind = "post.news", title = "A post", culture = "en", direction = "ltr", root = new { }, contents = Array.Empty<object>() },
            kindValues = Array.Empty<object>(),
            fieldStyles = new { },
            design = Design(),
            rights = new { postId = 7, canArrange = true, canPublish = true }
        };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/rights", StringComparison.Ordinal)) return Ok(new { postId = 7, canArrange = true, canPublish = true });
            if (path.EndsWith("/workspace", StringComparison.Ordinal)) return Ok(Workspace());
            if (path.EndsWith("/events", StringComparison.Ordinal)) return Ok(new { events = Array.Empty<object>(), last = 0, more = false });
            if (path.EndsWith("/check", StringComparison.Ordinal))
            {
                Checks++;
                return Ok(new
                {
                    valid = true, errors = 0, warnings = 1,
                    problems = new[] { new { severity = "warning", path = "jsonld/image", message = "The JSON-LD has no 'image'." } }
                });
            }
            if (Refuse && request.Method != HttpMethod.Get)
                return Task.FromResult(Json(new { status = 409, detail = "Changed meanwhile." }, HttpStatusCode.Conflict));
            if (path.EndsWith("/values", StringComparison.Ordinal))
            {
                PostVersion++;
                return Ok(Workspace());
            }
            if (path.EndsWith("/design/publish", StringComparison.Ordinal))
            {
                Published = true;
                return Ok(Design());
            }
            if (path.EndsWith("/design/unpublish", StringComparison.Ordinal))
            {
                Published = false;
                return Ok(Design());
            }
            if (path.EndsWith("/design", StringComparison.Ordinal))
            {
                if (request.Method == HttpMethod.Put) Version++;
                return Ok(Design());
            }
            return Ok(Array.Empty<object>()); // templates and block templates
        }

        private static Task<HttpResponseMessage> Ok(object value) => Task.FromResult(Json(value));

        private static HttpResponseMessage Json(object value, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = new StringContent(JsonSerializer.Serialize(value, StudioJson.Options), System.Text.Encoding.UTF8, "application/json") };
    }

    private static async Task<(StudioSession Session, List<StudioCommit> Commits)> Opened(Api api, string? owner = "editor-1")
    {
        var client = new ContentDesignerClient(new HttpClient(api) { BaseAddress = new Uri("http://localhost/") });
        var session = new StudioSession(7, () => client, e => e.Message, (_, _) => ValueTask.CompletedTask, owner: owner);
        (await session.OpenAsync()).ShouldBeTrue(session.Error);
        var commits = new List<StudioCommit>();
        ((IStudioCommits)session.Handle).Committed += commits.Add;
        return (session, commits);
    }

    private static void Hide(StudioSession session) =>
        session.Edit(v => DesignEditor.SetHidden(v, Views.Mobile, "content:a", true)).ShouldBeTrue();

    [Fact]
    public async Task A_design_save_is_told_with_the_user_the_new_version_and_the_session()
    {
        var api = new Api();
        var (session, commits) = await Opened(api);
        Hide(session);

        (await session.SaveAsync()).ShouldBeTrue(session.Error);

        var commit = commits.ShouldHaveSingleItem();
        commit.Kind.ShouldBe(StudioCommitKinds.Saved);
        commit.Target.ShouldBe(StudioCommitTargets.Design);
        commit.Studio.ShouldBe("contentdesigner");
        commit.ContextKey.ShouldBe("content.post");
        commit.ContextValue.ShouldBe("7");
        commit.UserId.ShouldBe("editor-1");
        commit.Version.ShouldBe(4);
        commit.Revision.ShouldBe(session.Handle.Revision);
        commit.View.ShouldBe(StudioViews.Mobile);
        commit.Republished.ShouldBeFalse();
        commit.At.ShouldBe(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Publish_saves_first_then_says_published_and_republished_the_second_time()
    {
        var api = new Api();
        var (session, commits) = await Opened(api);
        Hide(session);

        (await session.PublishAsync()).ShouldBeTrue(session.Error);
        (await session.PublishAsync()).ShouldBeTrue(session.Error);
        (await session.UnpublishAsync()).ShouldBeTrue(session.Error);

        commits.Select(c => (c.Kind, c.Republished)).ShouldBe([
            (StudioCommitKinds.Saved, false),
            (StudioCommitKinds.Published, false),
            (StudioCommitKinds.Published, true),
            (StudioCommitKinds.Unpublished, false)
        ]);
        commits.ShouldAllBe(c => c.Target == StudioCommitTargets.Design);
    }

    /// <summary>After publishing, Problems holds the publish check's findings (its warnings), not "not checked yet".</summary>
    [Fact]
    public async Task Publish_leaves_the_checks_warnings_in_problems()
    {
        var api = new Api();
        var (session, _) = await Opened(api);
        session.Report.ShouldBeNull();

        (await session.PublishAsync()).ShouldBeTrue(session.Error);

        api.Checks.ShouldBe(1);
        session.Report.ShouldNotBeNull();
        session.ReportStale.ShouldBeFalse();
        session.Problems.ShouldContain(p => p.Message.Contains("JSON-LD has no 'image'"));
    }

    [Fact]
    public async Task A_properties_value_save_is_told_as_values_of_the_content_with_the_posts_version()
    {
        var api = new Api();
        var (session, commits) = await Opened(api);

        (await session.EditContentValuesAsync(ContentId, JsonSerializer.SerializeToElement(new { text = "New" }),
            JsonSerializer.SerializeToElement(new { text = "Old" }))).ShouldBeTrue(session.Error);

        var commit = commits.ShouldHaveSingleItem();
        commit.Kind.ShouldBe(StudioCommitKinds.Saved);
        commit.Target.ShouldBe(StudioCommitTargets.Values);
        commit.PartId.ShouldBe("content:" + ContentId);
        commit.Version.ShouldBe(2);
    }

    [Fact]
    public async Task Nothing_is_told_when_the_server_refuses()
    {
        var api = new Api();
        var (session, commits) = await Opened(api);
        Hide(session);
        api.Refuse = true;

        (await session.SaveAsync()).ShouldBeFalse();
        (await session.UnpublishAsync()).ShouldBeFalse();

        commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_listener_that_throws_does_not_fail_the_save_and_others_still_hear_it()
    {
        var api = new Api();
        var (session, commits) = await Opened(api);
        ((IStudioCommits)session.Handle).Committed += _ => throw new InvalidOperationException("another module's bug");
        var after = new List<StudioCommit>();
        ((IStudioCommits)session.Handle).Committed += after.Add;
        Hide(session);

        (await session.SaveAsync()).ShouldBeTrue(session.Error);

        commits.ShouldHaveSingleItem();
        after.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Closing_the_session_lets_go_of_every_listener()
    {
        var api = new Api();
        var (session, commits) = await Opened(api, owner: null);
        var handle = session.Handle;
        Hide(session);
        (await session.SaveAsync()).ShouldBeTrue(session.Error);
        commits.ShouldHaveSingleItem().UserId.ShouldBeNull(); // not signed in: no user

        handle.Dispose();
        Hide(session);
        await session.SaveAsync();

        commits.Count.ShouldBe(1);
    }
}
