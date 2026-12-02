using System.Net;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// A content's lock in the studio: read only while another holds it, taken when the caller starts editing, kept while
/// they type, and never taken again by typing once lost.
/// </summary>
public class ContentLockTests
{
    private const string Content1 = "11111111-1111-1111-1111-111111111111";
    private const string Part = "content:" + Content1;
    private static readonly DateTimeOffset Start = new(2026, 11, 29, 9, 0, 0, TimeSpan.Zero);

    private DateTimeOffset _now = Start;
    private readonly List<string> _toasts = [];

    /// <summary>The module's API with one heading content, whose lock and lock answers a test sets.</summary>
    private sealed class Api : HttpMessageHandler
    {
        public object? Lock { get; set; }
        public HttpStatusCode LockAnswer { get; set; } = HttpStatusCode.OK;
        public bool Applies { get; set; } = true;
        public List<bool> LockCalls { get; } = [];
        public int Edits { get; private set; }

        private object Workspace() => new
        {
            post = new { id = 7, publicId = "pub-7", title = "A post", kind = "post.news", kindVersion = 1, version = 1 },
            contents = new[] { new { contentId = Content1, nodeId = "n-1", fieldKey = "block.heading", stage = "in-progress", @lock = Lock } },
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
                draft = StudioJson.ToApi(new DViews(new DView([new DRegion("body", "Section")], [new DPlacement(Part, "body", 0)]),
                    DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile)))
            },
            rights = new { postId = 7, canArrange = true, canPublish = true }
        };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/lock", StringComparison.Ordinal))
            {
                var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement;
                LockCalls.Add(body.GetProperty("refresh").GetBoolean());
                if (LockAnswer != HttpStatusCode.OK) return Json(new { status = (int)LockAnswer, detail = "Refused by Content." }, LockAnswer);
                return Json(new { applies = Applies, @lock = Applies ? Mine(Start.AddMinutes(30 + LockCalls.Count)) : null });
            }
            if (path.EndsWith("/text", StringComparison.Ordinal)) { Edits++; return Json(Workspace()); }
            if (path.EndsWith("/workspace", StringComparison.Ordinal)) return Json(Workspace());
            if (path.EndsWith("/rights", StringComparison.Ordinal)) return Json(new { postId = 7, canArrange = true, canPublish = true });
            if (path.EndsWith("/events", StringComparison.Ordinal)) return Json(new { events = Array.Empty<object>(), last = 0, more = false });
            return Json(Array.Empty<object>());
        }

        private static HttpResponseMessage Json(object value, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = new StringContent(JsonSerializer.Serialize(value, StudioJson.Options), System.Text.Encoding.UTF8, "application/json") };
    }

    private sealed class NoDrafts : IDraftStore
    {
        public Task<bool> SaveAsync(string key, StoredDraft draft) => Task.FromResult(true);
        public Task<StoredDraft?> LoadAsync(string key) => Task.FromResult<StoredDraft?>(null);
        public Task RemoveAsync(string key) => Task.CompletedTask;
    }

    private static object Mine(DateTimeOffset until) => new { holderId = "me", expiresAt = until, mine = true };

    private static object Theirs(DateTimeOffset until) => new { holderId = "writer-two-id", holderName = "Sara", expiresAt = until, mine = false };

    private async Task<StudioSession> Opened(Api api)
    {
        var client = new ContentDesignerClient(new HttpClient(api) { BaseAddress = new Uri("http://localhost/") });
        var session = new StudioSession(7, () => client, e => e.Message, (text, _) => { _toasts.Add(text); return ValueTask.CompletedTask; },
            new NoDrafts(), "editor-1") { Now = () => _now };
        (await session.OpenAsync()).ShouldBeTrue(session.Error);
        return session;
    }

    [Fact]
    public async Task Anothers_lock_makes_the_content_read_only_until_it_expires()
    {
        var session = await Opened(new Api { Lock = Theirs(Start.AddMinutes(30)) });

        session.CanEditText(Part).ShouldBeFalse();
        var held = session.LockedByOther(Part).ShouldNotBeNull();
        StudioText.Lock(held).ShouldContain("Sara");
        var before = session.TextState;

        _now = Start.AddMinutes(31);

        session.LockedByOther(Part).ShouldBeNull();
        session.CanEditText(Part).ShouldBeTrue();
        session.TextState.ShouldNotBe(before);
    }

    [Fact]
    public async Task Nothing_is_sent_or_locked_under_anothers_lock_and_the_caller_is_told_who_holds_it()
    {
        var api = new Api { Lock = Theirs(Start.AddMinutes(30)) };
        var session = await Opened(api);

        await session.StartTextEditAsync(Part);
        await session.KeepTextLockAsync(Part);
        (await session.EditTextAsync(Part, "Mine")).ShouldBeFalse();

        api.LockCalls.ShouldBeEmpty();
        api.Edits.ShouldBe(0);
        _toasts.ShouldHaveSingleItem().ShouldContain("Sara");
    }

    [Fact]
    public async Task Opening_takes_nothing_and_starting_to_edit_takes_the_lock()
    {
        var api = new Api();
        var session = await Opened(api);
        session.Select(Part);
        api.LockCalls.ShouldBeEmpty();

        await session.StartTextEditAsync(Part);

        api.LockCalls.ShouldBe([false]);
        session.LockOf(Content1).ShouldNotBeNull().Mine.ShouldBeTrue();
        session.CanEditText(Part).ShouldBeTrue();
    }

    [Fact]
    public async Task Typing_keeps_the_lock_at_most_once_a_minute()
    {
        var api = new Api();
        var session = await Opened(api);
        await session.StartTextEditAsync(Part);

        await session.KeepTextLockAsync(Part);
        _now = Start.AddSeconds(59);
        await session.KeepTextLockAsync(Part);
        api.LockCalls.ShouldBe([false]);
        _now = Start.AddSeconds(61);
        await session.KeepTextLockAsync(Part);
        await session.KeepTextLockAsync(Part);

        api.LockCalls.ShouldBe([false, true]);
    }

    [Fact]
    public async Task Typing_never_takes_a_lock_the_caller_does_not_hold()
    {
        var api = new Api();
        var session = await Opened(api);

        await session.KeepTextLockAsync(Part);
        await session.KeepTextLockAsync("prop:headline");
        await session.StartTextEditAsync("prop:headline");

        api.LockCalls.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_lost_lock_reloads_the_post_and_says_who_holds_it_now()
    {
        var api = new Api();
        var session = await Opened(api);
        await session.StartTextEditAsync(Part);
        (api.LockAnswer, api.Lock) = (HttpStatusCode.Conflict, Theirs(Start.AddMinutes(40)));
        _now = Start.AddMinutes(2);

        await session.KeepTextLockAsync(Part);

        session.CanEditText(Part).ShouldBeFalse();
        _toasts[^1].ShouldContain("Sara");
        api.LockCalls.ShouldBe([false, true]);
    }

    [Fact]
    public async Task A_content_without_locks_is_edited_as_before()
    {
        var api = new Api { Applies = false };
        var session = await Opened(api);

        await session.StartTextEditAsync(Part);
        _now = Start.AddMinutes(5);
        await session.KeepTextLockAsync(Part);

        api.LockCalls.ShouldBe([false]);
        session.LockOf(Content1).ShouldBeNull();
        (await session.EditTextAsync(Part, "Mine")).ShouldBeTrue(session.Error);
    }
}
