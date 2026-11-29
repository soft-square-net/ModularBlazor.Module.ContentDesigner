using System.Collections.Concurrent;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using soft.square.net.ContentDesigner.Rendering;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// The studio's pictures: Storage's short-lived links, asked with the user's token, shown in this browser only. A link
/// must never be saved, sent to the server or published.
/// </summary>
public class StudioAssetLinksTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string File = "0190b5a1-0000-7000-8000-0000000000f1";

    /// <summary>A clock that stands still until a test moves it; its timers fire as it passes them.</summary>
    private sealed class Clock : TimeProvider
    {
        private readonly List<Timer> _timers = [];
        public DateTimeOffset Now { get; private set; } = new(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new Timer(() => callback(state), Now + dueTime);
            lock (_timers) _timers.Add(timer);
            return timer;
        }

        public void Advance(TimeSpan by)
        {
            Now += by;
            List<Timer> due;
            lock (_timers) due = [.. _timers.Where(t => !t.Done && t.At <= Now)];
            foreach (var timer in due) timer.Fire();
        }

        private sealed class Timer(Action fire, DateTimeOffset at) : ITimer
        {
            public DateTimeOffset At => at;
            public bool Done { get; private set; }
            public void Fire() { Done = true; fire(); }
            public bool Change(TimeSpan dueTime, TimeSpan period) => false;
            public void Dispose() => Done = true;
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }

    /// <summary>Storage: a test says what the next answer is.</summary>
    private sealed class Storage
    {
        private readonly SemaphoreSlim _asked = new(0);
        public ConcurrentQueue<TaskCompletionSource<StudioLinkAnswer>> Waiting { get; } = new();
        public int Asked;

        public Task<StudioLinkAnswer> Ask(Guid file, CancellationToken ct)
        {
            var answer = new TaskCompletionSource<StudioLinkAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
            Interlocked.Increment(ref Asked);
            Waiting.Enqueue(answer);
            _asked.Release();
            return answer.Task;
        }

        public async Task<TaskCompletionSource<StudioLinkAnswer>> NextAsync()
        {
            (await _asked.WaitAsync(TimeSpan.FromSeconds(10), Ct)).ShouldBeTrue("the studio asked for no link");
            Waiting.TryDequeue(out var answer).ShouldBeTrue();
            return answer!;
        }
    }

    private static StudioLink Link(Clock clock, string ticket, int minutes = 5) =>
        new(new Uri($"http://api.test/api/storage/links/{ticket}"), clock.Now.AddMinutes(minutes));

    /// <summary>Resolves until the picture is the one expected (the answer is applied off the test's thread).</summary>
    private static async Task Shows(StudioAssetLinks links, string expected)
    {
        for (var i = 0; i < 500 && links.Resolve(File)!.Url != expected; i++) await Task.Delay(10, Ct);
        links.Resolve(File)!.Url.ShouldBe(expected);
    }

    [Fact]
    public void Only_a_Storage_file_id_gets_a_link()
    {
        var storage = new Storage();
        using var links = new StudioAssetLinks(storage.Ask, new Clock());

        links.Resolve("asset-1").ShouldBeNull();
        links.Resolve("https://cdn.example/a.jpg").ShouldBeNull();
        storage.Asked.ShouldBe(0);
    }

    [Fact]
    public async Task A_picture_waits_for_its_link_asked_once_and_renders_again_when_it_comes()
    {
        var (storage, clock) = (new Storage(), new Clock());
        using var links = new StudioAssetLinks(storage.Ask, clock);
        var changed = new SemaphoreSlim(0);
        links.Changed += () => changed.Release();

        links.Resolve(File)!.Url.ShouldBe(StudioAssetLinks.Waiting);
        links.Resolve(File)!.Url.ShouldBe(StudioAssetLinks.Waiting);
        (await storage.NextAsync()).SetResult(new(Link(clock, "first")));

        // The link shows just before the page is told to render again, so wait for the telling itself.
        (await changed.WaitAsync(TimeSpan.FromSeconds(10), Ct)).ShouldBeTrue("the page was not asked to render again");
        await Shows(links, "http://api.test/api/storage/links/first");
        storage.Asked.ShouldBe(1);
        changed.CurrentCount.ShouldBe(0); // told once
    }

    [Fact]
    public async Task A_link_is_renewed_before_it_expires_and_the_old_one_shows_meanwhile()
    {
        var (storage, clock) = (new Storage(), new Clock());
        using var links = new StudioAssetLinks(storage.Ask, clock);
        var changed = new SemaphoreSlim(0);
        links.Changed += () => changed.Release();
        links.Resolve(File);
        (await storage.NextAsync()).SetResult(new(Link(clock, "first")));
        (await changed.WaitAsync(TimeSpan.FromSeconds(10), Ct)).ShouldBeTrue();

        clock.Advance(TimeSpan.FromMinutes(4)); // a minute before the end: the page is asked to render again
        (await changed.WaitAsync(TimeSpan.FromSeconds(10), Ct)).ShouldBeTrue();
        links.Resolve(File)!.Url.ShouldEndWith("/first");
        (await storage.NextAsync()).SetResult(new(Link(clock, "second")));

        await Shows(links, "http://api.test/api/storage/links/second");
        storage.Asked.ShouldBe(2);
    }

    [Fact]
    public async Task A_refused_file_shows_no_picture_and_is_asked_again_later()
    {
        var (storage, clock) = (new Storage(), new Clock());
        using var links = new StudioAssetLinks(storage.Ask, clock);
        links.Resolve(File);
        (await storage.NextAsync()).SetResult(new(null, Refused: true));

        await Shows(links, StudioAssetLinks.Unavailable);
        links.AnyRefused.ShouldBeTrue();
        storage.Asked.ShouldBe(1); // rendering again does not ask again at once

        clock.Advance(StudioAssetLinks.RefusedFor);
        links.Resolve(File); // a shift may have started meanwhile
        (await storage.NextAsync()).SetResult(new(Link(clock, "now")));
        await Shows(links, "http://api.test/api/storage/links/now");
        links.AnyRefused.ShouldBeFalse();
    }

    [Fact]
    public async Task A_right_that_is_gone_takes_the_picture_with_it()
    {
        var (storage, clock) = (new Storage(), new Clock());
        using var links = new StudioAssetLinks(storage.Ask, clock);
        links.Resolve(File);
        (await storage.NextAsync()).SetResult(new(Link(clock, "first")));
        await Shows(links, "http://api.test/api/storage/links/first");

        clock.Advance(TimeSpan.FromMinutes(4));
        links.Resolve(File);
        (await storage.NextAsync()).SetResult(new(null, Refused: true));

        await Shows(links, StudioAssetLinks.Unavailable);
    }

    [Fact]
    public async Task A_failure_that_may_pass_is_tried_again_and_an_expired_link_is_not_shown()
    {
        var (storage, clock) = (new Storage(), new Clock());
        using var links = new StudioAssetLinks(storage.Ask, clock);
        var changed = new SemaphoreSlim(0);
        links.Changed += () => changed.Release();
        links.Resolve(File);
        (await storage.NextAsync()).SetException(new HttpRequestException("no network"));
        // Nothing changed to see; once the failure is taken in, a render after the wait asks again.
        for (var i = 0; i < 500 && storage.Asked < 2; i++)
        {
            clock.Advance(StudioAssetLinks.RetryAfter);
            links.Resolve(File);
            await Task.Delay(10, Ct);
        }
        (await storage.NextAsync()).SetResult(new(Link(clock, "first")));
        await Shows(links, "http://api.test/api/storage/links/first");

        clock.Advance(TimeSpan.FromMinutes(6)); // the link is over, and Storage does not answer
        links.Resolve(File)!.Url.ShouldBe(StudioAssetLinks.Waiting);
        (await storage.NextAsync()).SetResult(new(null));
        await Task.Delay(50, Ct);
        links.Resolve(File)!.Url.ShouldBe(StudioAssetLinks.Waiting);
    }

    [Fact]
    public void A_closed_studio_resolves_nothing()
    {
        var links = new StudioAssetLinks(new Storage().Ask, new Clock());
        links.Dispose();
        links.Dispose();

        links.Resolve(File).ShouldBeNull();
    }

    private sealed class Answers(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add($"{request.Method} {request.RequestUri}");
            return Task.FromResult(answer(request));
        }
    }

    private static async Task<(StudioLinkAnswer Answer, Answers Http)> FromStorage(HttpStatusCode status, string body = "")
    {
        var http = new Answers(_ => new HttpResponseMessage(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
        var ask = StudioAssetLinks.FromStorage(() => new HttpClient(http, disposeHandler: false) { BaseAddress = new Uri("https://api.test/") });
        return (await ask(Guid.Parse(File), Ct), http);
    }

    [Fact]
    public async Task The_link_is_Storages_own_inline_link_asked_of_the_API()
    {
        var (answer, http) = await FromStorage(HttpStatusCode.OK,
            """{"url":"http://pool-1:8080/api/storage/links/abc.def?x=1","expiresAt":"2026-11-20T09:05:00+00:00"}""");

        http.Asked.ShouldBe([$"GET https://api.test/api/storage/items/{File}/link?inline=true"]);
        // A link the module signed names the host as it saw the request: the browser uses the API's own address.
        answer.Link.ShouldNotBeNull().Url.AbsoluteUri.ShouldBe("https://api.test/api/storage/links/abc.def?x=1");
        answer.Link.ExpiresAt.ShouldBe(new DateTimeOffset(2026, 11, 20, 9, 5, 0, TimeSpan.Zero));
    }

    [Fact]
    public void Another_stores_link_is_left_exactly_as_it_is()
    {
        var signed = new Uri("https://s3.example/bucket/key?X-Amz-Signature=abc%2F1");
        StudioAssetLinks.OnApi(signed, new Uri("https://api.test/")).ShouldBeSameAs(signed);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "", true)]
    [InlineData(HttpStatusCode.NotFound, "", true)]
    [InlineData(HttpStatusCode.Conflict, "", false)]
    [InlineData(HttpStatusCode.InternalServerError, "", false)]
    [InlineData(HttpStatusCode.OK, """{"url":"javascript:alert(1)","expiresAt":"2026-11-20T09:05:00Z"}""", true)]
    [InlineData(HttpStatusCode.OK, """{"url":"/api/storage/links/x","expiresAt":"2026-11-20T09:05:00Z"}""", true)]
    public async Task An_answer_with_no_usable_link_gives_none(HttpStatusCode status, string body, bool refused)
    {
        var (answer, _) = await FromStorage(status, body);

        answer.Link.ShouldBeNull();
        answer.Refused.ShouldBe(refused);
    }

    /// <summary>The module's API, keeping everything the studio sends it.</summary>
    private sealed class Module : HttpMessageHandler
    {
        public List<string> Sent { get; } = [];

        private static object Design() => new
        {
            postId = 7, publicId = "pub-7", kind = "post.news", version = 1,
            draft = StudioJson.ToApi(new DViews(new DView([new DRegion("body", "Section")], [new DPlacement("content:" + File, "body", 0)]),
                DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile)))
        };

        private static object Rights() => new { postId = 7, canArrange = true, canPublish = true };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Sent.Add($"{request.Method} {request.RequestUri} {(request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct))}");
            var path = request.RequestUri!.AbsolutePath;
            object answer = path.Split('/')[^1] switch
            {
                "workspace" => new
                {
                    post = new { id = 7, publicId = "pub-7", title = "A post", kind = "post.news", kindVersion = 1, version = 1 },
                    contents = new[] { new { contentId = File, nodeId = "n-1", fieldKey = "block.image", stage = "accepted" } },
                    document = new
                    {
                        kind = "post.news", title = "A post", culture = "en", direction = "ltr", root = new { },
                        contents = new[] { new { id = File, nodeId = "n-1", fieldKey = "block.image", fieldVersion = 1, content = new { image = File, alt = "Stage" }, style = new { } } }
                    },
                    kindValues = Array.Empty<object>(),
                    fieldStyles = new { },
                    design = Design(),
                    rights = Rights()
                },
                "rights" => Rights(),
                "design" or "publish" => Design(),
                "check" => new { valid = true, errors = 0, warnings = 0, problems = Array.Empty<object>() },
                "preview" => new { html = "<p></p>" },
                "events" => new { events = Array.Empty<object>(), last = 0, more = false },
                _ => Array.Empty<object>()
            };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(answer, StudioJson.Options), System.Text.Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class Drafts : IDraftStore
    {
        public List<StoredDraft> Kept { get; } = [];
        public Task<bool> SaveAsync(string key, StoredDraft draft) { Kept.Add(draft); return Task.FromResult(true); }
        public Task<StoredDraft?> LoadAsync(string key) => Task.FromResult<StoredDraft?>(null);
        public Task RemoveAsync(string key) => Task.CompletedTask;
    }

    [Fact]
    public async Task The_canvas_shows_the_link_and_nothing_the_studio_keeps_or_sends_holds_it()
    {
        const string ticket = "very-secret-ticket";
        var module = new Module();
        var drafts = new Drafts();
        var client = new ContentDesignerClient(new HttpClient(module) { BaseAddress = new Uri("http://api.test/") });
        var session = new StudioSession(7, () => client, e => e.Message, (_, _) => ValueTask.CompletedTask, drafts, "editor-1");
        (await session.OpenAsync()).ShouldBeTrue(session.Error);

        var storage = new Storage();
        var clock = new Clock();
        using var links = new StudioAssetLinks(storage.Ask, clock);
        var settings = RenderMapping.Settings(new Uri("http://api.test/"), links);
        var renderer = new PageRenderer(new ServiceCollection().BuildServiceProvider(), NullLoggerFactory.Instance);
        Task<string> CanvasAsync() => renderer.RenderBodyAsync(
            RenderMapping.Page(session.Document!, RenderMapping.Design(session.Views!, session.BlockTemplates), session.View, session.CanEditText), settings);

        (await CanvasAsync()).ShouldNotContain(ticket);
        (await storage.NextAsync()).SetResult(new(Link(clock, ticket)));
        for (var i = 0; i < 500 && !(await CanvasAsync()).Contains(ticket); i++) await Task.Delay(10, Ct);
        (await CanvasAsync()).ShouldContain($"src=\"http://api.test/api/storage/links/{ticket}\"");

        // Everything that sends the design, the views or a value to the server.
        session.Edit(v => DesignEditor.SetHidden(v, Views.Mobile, "content:" + File, true)).ShouldBeTrue();
        await session.CheckAsync();
        await session.PreviewAsync(amp: false);
        await session.PreviewAsync(amp: true);
        (await session.SaveAsync()).ShouldBeTrue(session.Error);
        await session.SaveAsTemplateAsync("News", null, makeDefault: false);
        await session.PublishAsync();
        session.Edit(v => DesignEditor.SetHidden(v, Views.Mobile, "content:" + File, false)).ShouldBeTrue();
        await session.SuspendAsync(Ct); // the unsaved work is kept in the browser's storage

        module.Sent.ShouldContain(s => s.StartsWith("PUT ", StringComparison.Ordinal));
        foreach (var route in new[] { "/check", "/preview", "/design/publish" })
            module.Sent.ShouldContain(s => s.Contains(route));
        drafts.Kept.ShouldNotBeEmpty();
        module.Sent.ShouldAllBe(s => !s.Contains(ticket) && !s.Contains("/api/storage/links/"));
        JsonSerializer.Serialize(session.Document, StudioJson.Options).ShouldNotContain(ticket);
        JsonSerializer.Serialize(session.Views, StudioJson.Options).ShouldNotContain(ticket);
        JsonSerializer.Serialize(drafts.Kept, StudioJson.Options).ShouldNotContain(ticket);
        session.Document!.Assets.ShouldBeNull(); // the link lives in the render settings only
    }
}
