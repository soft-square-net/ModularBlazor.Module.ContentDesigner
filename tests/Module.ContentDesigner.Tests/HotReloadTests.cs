using soft.square.net.ModularBlazor.Abstractions.Live;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>The studio's hot reload: live nudges, catch-up from the feed, polling as the fallback.</summary>
public class HotReloadTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 11, 25, 9, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>
    /// Behaves like the platform's channel (1.0.0-preview.29 and later) where the studio can see it: the subscription says
    /// whether the topic is joined, the topic is joined before the channel says Connected, then OnJoined and the resync
    /// follow; a refusal, a revocation and the state.
    /// </summary>
    private sealed class FakeLive : ILiveChannel
    {
        public LiveState State { get; private set; } = LiveState.Connected;
        public event Action<LiveState>? StateChanged;
#pragma warning disable CS0067 // the studio uses the per-subscription resync
        public event Func<LiveResync, Task>? Resync;
#pragma warning restore CS0067
        public string? Refuse { get; set; }
        public string? Topic { get; private set; }
        public long? From { get; private set; }
        public Func<LiveMessage, Task>? Handler { get; private set; }
        public LiveSubscribeOptions? Options { get; private set; }
        public bool Left { get; private set; }
        public int Subscribes { get; private set; }
        private Subscription? _subscription;

        public async Task<IAsyncDisposable> SubscribeAsync(string topic, Func<LiveMessage, Task> handler, long? fromSequence = null,
            LiveSubscribeOptions? options = null, CancellationToken ct = default)
        {
            if (State == LiveState.Connected && Refuse is not null) throw new LiveSubscriptionException(topic, Refuse);
            Subscribes++;
            (Topic, From, Handler, Options) = (topic, fromSequence, handler, options);
            _subscription = new Subscription(this, topic);
            if (State == LiveState.Connected)
            {
                _subscription.IsJoined = true;
                await RaiseJoinedAsync(fromSequence is not null ? LiveResyncReason.Subscribed : null);
            }
            return _subscription;
        }

        public Task SendAsync(long? eventId = null) => Handler!(new LiveMessage(Topic!, "post.changed",
            eventId is null ? null : System.Text.Json.JsonSerializer.SerializeToElement(new { eventId, type = "post.changed" }),
            null, DateTimeOffset.UtcNow));

        /// <summary>
        /// Moves the channel to <paramref name="state"/>. Connected joins the topic first (as the platform does: it says
        /// Connected only once every topic joined), then raises the join and the reconnect's resync. <paramref name="joined"/>
        /// false is a connection whose join has not happened (the platform never reports it, the studio must still poll).
        /// </summary>
        public async Task SetStateAsync(LiveState state, bool joined = true)
        {
            var join = state == LiveState.Connected && joined && _subscription is { IsJoined: false };
            if (_subscription is not null) _subscription.IsJoined = state == LiveState.Connected && (joined || _subscription.IsJoined);
            State = state;
            StateChanged?.Invoke(state);
            if (join) await RaiseJoinedAsync(LiveResyncReason.Reconnected);
        }

        /// <summary>A message with no feed row, as NewsRoom and Elsa send on the post's topic.</summary>
        public Task SendWorkflowAsync(string type) => Handler!(new LiveMessage(Topic!, type, null, null, DateTimeOffset.UtcNow));

        public Task RevokeAsync(string reason)
        {
            if (_subscription is not null) _subscription.IsJoined = false;
            return Options!.OnRevoked!(reason);
        }

        private async Task RaiseJoinedAsync(LiveResyncReason? reason)
        {
            if (Options?.OnJoined is { } joined) await joined();
            if (reason is { } why && Options?.OnResync is { } resync) await resync(new LiveResync(Topic!, From, why));
        }

        private sealed class Subscription(FakeLive live, string topic) : ILiveSubscription
        {
            public string Topic => topic;
            public bool IsJoined { get; set; }
            public Task WhenJoinedAsync(CancellationToken ct = default) => Task.CompletedTask;

            public ValueTask DisposeAsync()
            {
                live.Left = true;
                IsJoined = false;
                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class Feed
    {
        public int Reads { get; private set; }
        public TaskCompletionSource? Hold { get; set; }

        public async Task<bool> CatchUpAsync(CancellationToken ct)
        {
            Reads++;
            if (Hold is { } hold) await hold.Task;
            return false;
        }
    }

    private static (StudioHotReload Reload, Feed Feed, Clock Clock) Make(ILiveChannel? live, bool hidden = false)
    {
        var feed = new Feed();
        var clock = new Clock();
        var reload = new StudioHotReload(42, feed.CatchUpAsync, () => 17, live, () => Task.FromResult(hidden), clock,
            (_, _) => Task.CompletedTask); // the waits between reads pass at once
        return (reload, feed, clock);
    }

    [Fact]
    public void The_topic_is_contents_post_topic() => StudioHotReload.Topic(42).ShouldBe("content:post:42");

    [Fact]
    public async Task Without_a_live_channel_it_polls_while_the_page_is_visible()
    {
        var (reload, feed, _) = Make(live: null);
        await reload.StartAsync(TestContext.Current.CancellationToken);

        reload.Mode.ShouldBe(StudioSync.Polling);
        await reload.TickAsync(TestContext.Current.CancellationToken);
        await reload.TickAsync(TestContext.Current.CancellationToken);
        feed.Reads.ShouldBe(2);

        var (hiddenReload, hiddenFeed, _) = Make(live: null, hidden: true);
        await hiddenReload.TickAsync(TestContext.Current.CancellationToken);
        hiddenFeed.Reads.ShouldBe(0);
    }

    [Fact]
    public async Task Joined_it_catches_up_once_then_follows_messages_instead_of_polling()
    {
        var live = new FakeLive();
        var (reload, feed, clock) = Make(live);
        await reload.StartAsync(TestContext.Current.CancellationToken);
        await reload.CatchUpAsync(TestContext.Current.CancellationToken); // waits for the read the join started

        live.Topic.ShouldBe("content:post:42");
        live.From.ShouldBe(17); // from the last feed event the studio read
        reload.Mode.ShouldBe(StudioSync.Live);
        var afterJoin = feed.Reads;
        afterJoin.ShouldBeGreaterThanOrEqualTo(1);

        await reload.TickAsync(TestContext.Current.CancellationToken); // live: no polling
        feed.Reads.ShouldBe(afterJoin);

        await live.SendAsync();
        await reload.CatchUpAsync(TestContext.Current.CancellationToken);
        feed.Reads.ShouldBeGreaterThan(afterJoin);

        var beforeSafety = feed.Reads;
        clock.Now += StudioHotReload.LiveSafetyEvery;
        await reload.TickAsync(TestContext.Current.CancellationToken); // the slow safety read
        feed.Reads.ShouldBe(beforeSafety + 1);
    }

    [Fact]
    public async Task A_refused_topic_falls_back_to_polling()
    {
        var live = new FakeLive { Refuse = "unknown-topic" }; // Content does not offer the post topic
        var (reload, feed, _) = Make(live);
        await reload.StartAsync(TestContext.Current.CancellationToken);

        reload.Mode.ShouldBe(StudioSync.Polling);
        reload.Refused.ShouldBe("unknown-topic");
        await reload.TickAsync(TestContext.Current.CancellationToken);
        feed.Reads.ShouldBe(1);
    }

    [Fact]
    public async Task It_polls_while_the_connection_is_down_and_catches_up_when_it_is_back()
    {
        var live = new FakeLive();
        var (reload, feed, _) = Make(live);
        await reload.StartAsync(TestContext.Current.CancellationToken);
        await reload.CatchUpAsync(TestContext.Current.CancellationToken);

        await live.SetStateAsync(LiveState.Reconnecting);
        reload.Mode.ShouldBe(StudioSync.Polling);
        var before = feed.Reads;
        await reload.TickAsync(TestContext.Current.CancellationToken);
        feed.Reads.ShouldBe(before + 1);

        // Connected, but the topic not joined again yet: still polling.
        await live.SetStateAsync(LiveState.Connected, joined: false);
        reload.Mode.ShouldBe(StudioSync.Polling);

        await live.SetStateAsync(LiveState.Connected); // the reconnect's resync
        await reload.CatchUpAsync(TestContext.Current.CancellationToken);
        reload.Mode.ShouldBe(StudioSync.Live);
        feed.Reads.ShouldBeGreaterThan(before + 1);
    }

    /// <summary>
    /// The reported case: ending "act as" restarts the platform's channel for the new identity, a join on the half-started
    /// connection fails and the channel reconnects (Platform 1.0.0-preview.29). The studio polls meanwhile and, once the
    /// channel is back with the topic joined, shows live again and catches up from the feed, on the subscription it had:
    /// it neither leaves nor subscribes again.
    /// </summary>
    [Fact]
    public async Task Act_as_ends_the_channel_reconnects_and_the_studio_is_live_again_without_its_own_heal()
    {
        var live = new FakeLive();
        var (reload, feed, clock) = Make(live);
        var changes = 0;
        reload.Changed += () => changes++;
        await reload.StartAsync(TestContext.Current.CancellationToken);
        await reload.CatchUpAsync(TestContext.Current.CancellationToken);
        reload.Mode.ShouldBe(StudioSync.Live);

        await live.SetStateAsync(LiveState.Reconnecting); // "act as" ended: the channel restarts for the new identity
        reload.Mode.ShouldBe(StudioSync.Polling);
        await live.SetStateAsync(LiveState.Reconnecting); // the join failed on the half-started connection: it reconnects
        var before = feed.Reads;
        clock.Now += TimeSpan.FromSeconds(30); // well past the old 10 s grace: the studio does nothing of its own
        await reload.TickAsync(TestContext.Current.CancellationToken);
        feed.Reads.ShouldBe(before + 1); // still polling while away
        reload.Mode.ShouldBe(StudioSync.Polling);

        changes = 0;
        await live.SetStateAsync(LiveState.Connected); // back, the topic joined, then the reconnect's resync
        await reload.CatchUpAsync(TestContext.Current.CancellationToken);

        reload.Mode.ShouldBe(StudioSync.Live);
        changes.ShouldBeGreaterThan(0); // the tag is told to say live
        feed.Reads.ShouldBeGreaterThan(before + 1); // the change-feed catch-up after the reconnect
        live.Subscribes.ShouldBe(1);
        live.Left.ShouldBeFalse();
        reload.Refused.ShouldBeNull();
    }

    /// <summary>
    /// Connected with the topic not joined (which the platform no longer reports): the studio polls and leaves the join to
    /// the platform; it does not subscribe again however long it lasts.
    /// </summary>
    [Fact]
    public async Task Connected_but_not_joined_keeps_polling_and_never_subscribes_again()
    {
        var live = new FakeLive();
        var (reload, feed, clock) = Make(live);
        await reload.StartAsync(TestContext.Current.CancellationToken);
        await reload.CatchUpAsync(TestContext.Current.CancellationToken);
        await live.SetStateAsync(LiveState.Reconnecting);
        await live.SetStateAsync(LiveState.Connected, joined: false);

        var before = feed.Reads;
        for (var i = 0; i < 5; i++)
        {
            clock.Now += StudioHotReload.PollEvery * 4;
            await reload.TickAsync(TestContext.Current.CancellationToken);
        }

        reload.Mode.ShouldBe(StudioSync.Polling);
        feed.Reads.ShouldBe(before + 5);
        live.Subscribes.ShouldBe(1);
        live.Left.ShouldBeFalse();
    }

    [Fact]
    public async Task A_revoked_topic_falls_back_to_polling()
    {
        var live = new FakeLive();
        var (reload, feed, _) = Make(live);
        await reload.StartAsync(TestContext.Current.CancellationToken);
        reload.Mode.ShouldBe(StudioSync.Live);

        await live.RevokeAsync("revoked"); // the user's shift ended
        reload.Mode.ShouldBe(StudioSync.Polling);
        reload.Refused.ShouldBe("revoked");
    }

    [Fact]
    public async Task Subscribing_while_offline_polls_until_joined()
    {
        var live = new FakeLive();
        await live.SetStateAsync(LiveState.Offline);
        var (reload, _, _) = Make(live);
        await reload.StartAsync(TestContext.Current.CancellationToken);
        reload.Mode.ShouldBe(StudioSync.Polling);

        await live.SetStateAsync(LiveState.Connected);
        reload.Mode.ShouldBe(StudioSync.Live);
    }

    [Fact]
    public async Task Catch_ups_never_overlap_and_requests_meanwhile_make_one_more_read()
    {
        var (reload, feed, _) = Make(live: null);
        feed.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var first = reload.CatchUpAsync(TestContext.Current.CancellationToken);
        while (feed.Reads == 0) await Task.Delay(5, TestContext.Current.CancellationToken);
        var second = reload.CatchUpAsync(TestContext.Current.CancellationToken);
        var third = reload.CatchUpAsync(TestContext.Current.CancellationToken);
        feed.Reads.ShouldBe(1); // the first still runs

        feed.Hold.SetResult();
        await Task.WhenAll(first, second, third);
        feed.Reads.ShouldBe(2); // the two asked meanwhile: one more read
    }

    /// <summary>
    /// Content's feed as the studio meets it: a row shows only once it is older than the event delay. Time passes only
    /// when the hot reload waits.
    /// </summary>
    private sealed class HeldBackFeed
    {
        private static readonly TimeSpan EventDelay = TimeSpan.FromSeconds(2);
        private readonly List<(long Id, TimeSpan At)> _rows = [];
        private TimeSpan _now;

        public long LastEvent { get; private set; } = 17;
        public List<TimeSpan> ReadAt { get; } = [];
        public List<TimeSpan> Waits { get; } = [];
        public Dictionary<long, TimeSpan> Shown { get; } = [];

        public void Commit(long id) => _rows.Add((id, _now));

        public Task<bool> CatchUpAsync(CancellationToken ct)
        {
            ReadAt.Add(_now);
            var rows = _rows.Where(r => r.Id > LastEvent && r.At <= _now - EventDelay).OrderBy(r => r.Id).ToList();
            foreach (var row in rows) Shown[row.Id] = _now - row.At;
            if (rows.Count > 0) LastEvent = rows[^1].Id;
            return Task.FromResult(rows.Count > 0);
        }

        public Task WaitAsync(TimeSpan wait, CancellationToken ct)
        {
            Waits.Add(wait);
            _now += wait;
            return Task.CompletedTask;
        }
    }

    private static async Task<(StudioHotReload Reload, HeldBackFeed Feed, FakeLive Live)> JoinedHeldBack()
    {
        var live = new FakeLive();
        var feed = new HeldBackFeed();
        var reload = new StudioHotReload(42, feed.CatchUpAsync, () => feed.LastEvent, live, () => Task.FromResult(false), new Clock(), feed.WaitAsync);
        await reload.StartAsync(TestContext.Current.CancellationToken);
        await Idle(reload);
        feed.ReadAt.Clear();
        feed.Waits.Clear();
        return (reload, feed, live);
    }

    /// <summary>Waits until no read runs (asking for one while a read runs returns that run).</summary>
    private static async Task Idle(StudioHotReload reload)
    {
        for (var i = 0; i < 5; i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        await reload.CatchUpAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_nudge_ahead_of_the_feed_is_read_again_until_the_row_it_names_shows()
    {
        var (_, feed, live) = await JoinedHeldBack();

        feed.Commit(18);
        await live.SendAsync(18); // at once, as Content sends it: the feed still holds the row back
        for (var i = 0; i < 100 && feed.LastEvent < 18; i++) await Task.Delay(10, TestContext.Current.CancellationToken);

        feed.LastEvent.ShouldBe(18);
        feed.ReadAt.Count.ShouldBe(3); // at once, 1.2 s and 2.2 s later
        feed.Shown[18].ShouldBeLessThan(TimeSpan.FromSeconds(2.5)); // not at the next change, or after 60 s
    }

    [Fact]
    public async Task A_row_the_feed_never_shows_is_given_up_after_the_last_retry()
    {
        var (reload, feed, live) = await JoinedHeldBack();

        await live.SendAsync(99);
        for (var i = 0; i < 100 && feed.Waits.Count < StudioHotReload.Retries.Count; i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        await Task.Delay(50, TestContext.Current.CancellationToken);

        feed.Waits.ShouldBe(StudioHotReload.Retries);
        feed.ReadAt.Count.ShouldBe(StudioHotReload.Retries.Count + 1);

        await reload.CatchUpAsync(TestContext.Current.CancellationToken); // a later tick reads once
        feed.ReadAt.Count.ShouldBe(StudioHotReload.Retries.Count + 2);
    }

    [Fact]
    public async Task A_newer_message_does_not_wait_out_an_older_rows_retry()
    {
        var live = new FakeLive();
        var feed = new HeldBackFeed();
        var stuck = false; // from here on a wait ends only when it is cancelled
        var waits = 0;
        var reload = new StudioHotReload(42, feed.CatchUpAsync, () => feed.LastEvent, live, () => Task.FromResult(false), new Clock(),
            (wait, ct) =>
            {
                if (!stuck) return feed.WaitAsync(wait, ct);
                Interlocked.Increment(ref waits);
                return Task.Delay(Timeout.InfiniteTimeSpan, ct);
            });
        await reload.StartAsync(TestContext.Current.CancellationToken);
        await Idle(reload);
        feed.ReadAt.Clear();
        stuck = true;

        await live.SendAsync(98); // a row the feed does not show yet: the studio waits
        for (var i = 0; i < 100 && Volatile.Read(ref waits) < 1; i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        feed.ReadAt.Count.ShouldBe(1);

        await live.SendAsync(99);
        for (var i = 0; i < 100 && Volatile.Read(ref waits) < 2; i++) await Task.Delay(10, TestContext.Current.CancellationToken);

        feed.ReadAt.Count.ShouldBe(2); // read at once, then waiting again
        waits.ShouldBe(2);
    }

    [Fact]
    public async Task A_resync_reads_once_more_for_a_row_still_held_back()
    {
        var (_, feed, live) = await JoinedHeldBack();

        feed.Commit(18);
        await live.SetStateAsync(LiveState.Reconnecting);
        await live.SetStateAsync(LiveState.Connected); // no message will name row 18
        for (var i = 0; i < 100 && feed.LastEvent < 18; i++) await Task.Delay(10, TestContext.Current.CancellationToken);

        feed.LastEvent.ShouldBe(18);
        feed.Waits.ShouldBe([StudioHotReload.SettleDelay]);
    }

    [Theory]
    [InlineData("""{ "eventId": 21, "type": "content.changed" }""", 21L)]
    [InlineData("""{ "type": "content.changed" }""", null)]
    [InlineData("""[ 1 ]""", null)]
    public void The_row_a_message_names_is_its_event_id(string payload, long? expected) =>
        StudioHotReload.EventOf(new LiveMessage("content:post:42", "post.changed",
            System.Text.Json.JsonDocument.Parse(payload).RootElement.Clone(), null, DateTimeOffset.UtcNow)).ShouldBe(expected);

    [Fact]
    public async Task Closing_leaves_the_topic()
    {
        var live = new FakeLive();
        var (reload, _, _) = Make(live);
        await reload.StartAsync(TestContext.Current.CancellationToken);

        await reload.DisposeAsync();
        live.Left.ShouldBeTrue();
    }

    // ───────────── rights and workflow pushed on the post's topic (research #23) ─────────────

    private static List<StudioNudge> Nudges(StudioHotReload reload)
    {
        var nudges = new List<StudioNudge>();
        reload.Nudged += why =>
        {
            lock (nudges) nudges.Add(why);
            return Task.CompletedTask;
        };
        return nudges;
    }

    private static async Task SettledAsync(StudioHotReload reload)
    {
        await reload.CatchUpAsync(TestContext.Current.CancellationToken);
        await Task.Delay(20, TestContext.Current.CancellationToken); // the nudges run on their own
    }

    [Theory]
    [InlineData("newsroom.project.changed")]
    [InlineData("elsa.run.changed")]
    public async Task A_workflow_message_nudges_the_rights_and_workflow_without_reading_the_feed(string type)
    {
        var live = new FakeLive();
        var (reload, feed, _) = Make(live);
        var nudges = Nudges(reload);
        await reload.StartAsync(TestContext.Current.CancellationToken);
        await SettledAsync(reload);
        var reads = feed.Reads;
        nudges.Clear();

        await live.SendWorkflowAsync(type);
        await SettledAsync(reload);

        nudges.ShouldBe([StudioNudge.Workflow]);
        feed.Reads.ShouldBe(reads + 1); // only the read SettledAsync asked for
        StudioHotReload.IsWorkflow(new LiveMessage("t", type, null, null, DateTimeOffset.UtcNow)).ShouldBeTrue();
        StudioHotReload.IsWorkflow(new LiveMessage("t", StudioHotReload.FeedMessage, null, null, DateTimeOffset.UtcNow)).ShouldBeFalse();
    }

    [Fact]
    public async Task A_join_and_a_reconnect_read_the_rights_and_workflow_again()
    {
        var live = new FakeLive();
        var (reload, _, _) = Make(live);
        var nudges = Nudges(reload);
        await reload.StartAsync(TestContext.Current.CancellationToken);
        await SettledAsync(reload);
        nudges.ShouldBe([StudioNudge.Rejoined]);

        await live.SetStateAsync(LiveState.Reconnecting);
        await live.SetStateAsync(LiveState.Connected);
        await SettledAsync(reload);

        nudges.ShouldBe([StudioNudge.Rejoined, StudioNudge.Rejoined]);
    }

    [Fact]
    public async Task While_live_the_one_safety_read_comes_every_minute()
    {
        var live = new FakeLive();
        var (reload, feed, clock) = Make(live);
        var nudges = Nudges(reload);
        await reload.StartAsync(TestContext.Current.CancellationToken);
        await SettledAsync(reload);
        nudges.Clear();
        var reads = feed.Reads;

        clock.Now += StudioHotReload.PollingSafetyEvery;
        await reload.TickAsync(TestContext.Current.CancellationToken);
        nudges.ShouldBeEmpty(); // pushed: no 15 s rights check any more

        clock.Now += StudioHotReload.LiveSafetyEvery;
        await reload.TickAsync(TestContext.Current.CancellationToken);
        await reload.TickAsync(TestContext.Current.CancellationToken);

        nudges.ShouldBe([StudioNudge.Safety]);
        feed.Reads.ShouldBe(reads + 1);
    }

    [Fact]
    public async Task Without_the_topic_the_rights_and_workflow_are_read_every_fifteen_seconds()
    {
        var (reload, feed, clock) = Make(live: null);
        var nudges = Nudges(reload);
        await reload.StartAsync(TestContext.Current.CancellationToken);

        await reload.TickAsync(TestContext.Current.CancellationToken);
        nudges.ShouldBeEmpty();
        clock.Now += StudioHotReload.PollingSafetyEvery;
        await reload.TickAsync(TestContext.Current.CancellationToken);
        await reload.TickAsync(TestContext.Current.CancellationToken);

        nudges.ShouldBe([StudioNudge.Safety]);
        feed.Reads.ShouldBe(3); // the feed still every tick

        var (hidden, _, hiddenClock) = Make(live: null, hidden: true);
        var none = Nudges(hidden);
        hiddenClock.Now += StudioHotReload.LiveSafetyEvery;
        await hidden.TickAsync(TestContext.Current.CancellationToken);
        none.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_failing_nudge_handler_does_not_stop_the_reload()
    {
        var live = new FakeLive();
        var (reload, feed, _) = Make(live);
        reload.Nudged += _ => throw new InvalidOperationException("rights not answered");
        await reload.StartAsync(TestContext.Current.CancellationToken);
        await SettledAsync(reload);

        await live.SendWorkflowAsync("elsa.run.changed");
        await live.SendAsync();
        await SettledAsync(reload);

        feed.Reads.ShouldBeGreaterThanOrEqualTo(2);
    }
}
