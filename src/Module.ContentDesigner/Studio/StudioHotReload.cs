using soft.square.net.ModularBlazor.Abstractions.Live;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>Why the studio should read the post's rights and its workflow again (<see cref="StudioHotReload.Nudged"/>).</summary>
public enum StudioNudge
{
    /// <summary>NewsRoom (the project, its approval) or Elsa (the run) said on the post's topic that the workflow moved.</summary>
    Workflow,

    /// <summary>Joined the topic, or joined it again after a reconnect or a gap: what was missed is read again.</summary>
    Rejoined,

    /// <summary>The one slow safety read (<see cref="StudioHotReload.LiveSafetyEvery"/>, or <see cref="StudioHotReload.PollingSafetyEvery"/> without the topic).</summary>
    Safety
}

/// <summary>How the studio learns that the post's contents changed.</summary>
public enum StudioSync
{
    /// <summary>Reads the post's change feed every <see cref="StudioHotReload.PollEvery"/> while the page is visible.</summary>
    Polling,

    /// <summary>Joined to the post's live topic: each message makes it read the feed at once.</summary>
    Live
}

/// <summary>
/// The studio's hot reload (phase 6a). Content owns the post, so the studio listens on Content's live topic for it
/// (<c>content:post:{id}</c>, see <see cref="Topic"/>) through the platform's <see cref="ILiveChannel"/>. A message is only
/// a nudge: the studio always reads what changed from the post's change feed (<c>?after=</c> the last event it read), which
/// also catches up after a reconnect or a gap (the channel's resync). Polling every 4 s is the fallback: while the app has
/// no live channel, while the channel is not connected or the topic not joined yet, and when the server refused or
/// revoked the topic (for example while Content does not offer it). While live, a slow safety read
/// (<see cref="LiveSafetyEvery"/>) covers a message lost on the way (messages are best effort).
/// Catch-ups never overlap: one asked for while another runs is done once more right after it.
/// <para>The post's rights and workflow are pushed on the same topic (research #23): Content's feed rows already say when a
/// lock, an assignment, a stage or the post's scopes change (the session reads the rights again after such rows), NewsRoom
/// sends <c>newsroom.project.changed</c> when the post's project moves or is approved, and Elsa sends
/// <c>elsa.run.changed</c> each time it saves the post's run. Those two carry no data and name no feed row: they raise
/// <see cref="Nudged"/> (<see cref="StudioNudge.Workflow"/>), and the studio reads the rights and the workflow again
/// through the API, which applies who may see what. A join or a reconnect raises it too (<see cref="StudioNudge.Rejoined"/>),
/// and so does the one safety read (<see cref="StudioNudge.Safety"/>), so nothing else in the studio polls. Rights the
/// platform grants (a shift's check-in) send nothing yet: the safety read, or the topic's revocation when they end, covers
/// them.</para>
/// <para>A nudge is ahead of the feed: Content sends it as the change commits, but its feed holds back the newest rows
/// (<c>Content:EventDelay</c>, 2 s by default) so that a slower save cannot land behind an id a reader already passed. The
/// message names the row (<c>eventId</c>), so while the studio has not read that far it reads again, after
/// <see cref="Retries"/>. The feed and its ordering stay as they are, and the studio needs to know neither the delay nor
/// the server's clock. A join or a resync names no row; one more read follows it after <see cref="SettleDelay"/>.</para>
/// </summary>
public sealed class StudioHotReload : IAsyncDisposable
{
    public static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(4);
    public static readonly TimeSpan LiveSafetyEvery = TimeSpan.FromSeconds(60);

    /// <summary>
    /// The safety read of the rights and the workflow while the studio polls (no topic): nothing is pushed then, so it is as
    /// often as the studio used to ask for the rights.
    /// </summary>
    public static readonly TimeSpan PollingSafetyEvery = TimeSpan.FromSeconds(15);

    /// <summary>Content's message type (it names a feed row); others on the topic name none.</summary>
    public const string FeedMessage = "post.changed";

    /// <summary>
    /// The waits before each further read while the row a message named is not in the feed yet: soon enough for the default
    /// delay (the second read is 2.2 s after the nudge), and long enough in all (about 17 s) for a longer one. After the
    /// last, the next message, tick or safety read takes over (the row may be one the feed no longer shows for this post).
    /// </summary>
    public static IReadOnlyList<TimeSpan> Retries { get; } =
        [.. new[] { 1.2, 1, 1, 2, 4, 8 }.Select(seconds => TimeSpan.FromSeconds(seconds))];

    /// <summary>The wait before the one further read after a join or a resync.</summary>
    public static readonly TimeSpan SettleDelay = TimeSpan.FromSeconds(3);

    /// <summary>
    /// How long the channel may say it is connected while the topic is still not joined before the studio subscribes again
    /// (<see cref="TickAsync"/>). A reconnect joins the topic and says so (its resync) at once; a connection that came up
    /// while the join failed never does, and the studio would otherwise poll until the next disconnect. Seen after ending
    /// "act as": the platform's channel restarts for the new identity, and the old connection's late close starts another
    /// connect round over a hub that is still connecting, whose joins fail while the channel reports Connected.
    /// </summary>
    public static readonly TimeSpan JoinGrace = TimeSpan.FromSeconds(10);

    private readonly Func<CancellationToken, Task<bool>> _catchUp;
    private readonly Func<long> _lastEvent;
    private readonly ILiveChannel? _live;
    private readonly Func<Task<bool>> _hidden;
    private readonly TimeProvider _time;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private long _awaited; // the newest feed row a message named and the studio has not read
    private int _attempt;
    private bool _settle;
    private CancellationTokenSource? _waiting; // the wait between two reads, which a newer message ends
    private readonly object _gate = new();
    private IAsyncDisposable? _subscription;
    private bool _joined;
    private Task? _running;
    private bool _again;
    private DateTimeOffset _lastCatchUp;
    private DateTimeOffset _lastSafety;
    private DateTimeOffset? _unjoinedSince; // connected, subscribed, not joined: since when (see JoinGrace)
    private CancellationToken _ct;
    private bool _disposed;

    /// <param name="catchUp">Reads the feed after the last event and reloads what changed (<see cref="StudioSession.CatchUpAsync"/>).</param>
    /// <param name="lastEvent">The last feed event read: the sequence the subscription starts from.</param>
    /// <param name="live">The app's live channel, or null when the host has none.</param>
    /// <param name="hidden">Whether the page is hidden (no polling then; live messages are still followed).</param>
    public StudioHotReload(int postId, Func<CancellationToken, Task<bool>> catchUp, Func<long> lastEvent, ILiveChannel? live,
        Func<Task<bool>> hidden, TimeProvider? time = null, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        PostId = postId;
        _catchUp = catchUp;
        _lastEvent = lastEvent;
        _live = live;
        _hidden = hidden;
        _time = time ?? TimeProvider.System;
        _delay = delay ?? ((wait, ct) => Task.Delay(wait, _time, ct));
        _lastCatchUp = _lastSafety = _time.GetUtcNow();
    }

    /// <summary>The topic Content publishes the post's changes to (the hub adds the tenant).</summary>
    public static string Topic(int postId) => $"content:post:{postId.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    public int PostId { get; }

    public StudioSync Mode =>
        _live is { State: LiveState.Connected } && _subscription is not null && _joined && Refused is null ? StudioSync.Live : StudioSync.Polling;

    /// <summary>Why the live topic is not used (the server's answer: <c>unknown-topic</c>, <c>forbidden</c>, <c>revoked</c>...), or null.</summary>
    public string? Refused { get; private set; }

    /// <summary>Raised when <see cref="Mode"/> or <see cref="Refused"/> may have changed.</summary>
    public event Action? Changed;

    /// <summary>
    /// Raised when the post's rights and workflow should be read again: a workflow message, a join or reconnect, or the
    /// safety read. The handler is awaited; a failure in it is the handler's.
    /// </summary>
    public event Func<StudioNudge, Task>? Nudged;

    /// <summary>Raised when the server revokes the topic: the caller's rights changed (a shift may have ended).</summary>
    public event Func<string, Task>? Revoked;

    /// <summary>Joins the post's live topic, when the app has a live channel; polling covers the time until it is joined.</summary>
    public Task StartAsync(CancellationToken ct)
    {
        _ct = ct;
        if (_live is null) return Task.CompletedTask;
        _live.StateChanged += OnStateChanged;
        return JoinAsync(ct);
    }

    /// <summary>Joins the topic again after the server refused or revoked it (the caller's rights returned).</summary>
    public Task RejoinAsync()
    {
        if (_live is null || _disposed || Refused is null) return Task.CompletedTask;
        Refused = null;
        _joined = false;
        return JoinAsync(_ct);
    }

    private async Task JoinAsync(CancellationToken ct)
    {
        try
        {
            var subscription = await _live!.SubscribeAsync(Topic(PostId), OnMessageAsync, _lastEvent(),
                new LiveSubscribeOptions { OnResync = OnResyncAsync, OnRevoked = OnRevokedAsync }, ct);
            if (_disposed || Refused is not null)
            {
                await subscription.DisposeAsync();
                return;
            }
            _subscription = subscription;
        }
        catch (LiveSubscriptionException e)
        {
            Refused = e.Error;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Refused = "error"; // the channel failed: polling it is
        }
        Changed?.Invoke();
    }

    /// <summary>Ticks every <see cref="PollEvery"/> until cancelled.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(PollEvery, _time);
        try
        {
            while (await timer.WaitForNextTickAsync(ct)) await TickAsync(ct);
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>
    /// One timer tick, the studio's only one: while polling, reads the feed when the page is visible, and the rights and
    /// workflow every <see cref="PollingSafetyEvery"/>; while live, reads the feed only when the last read is older than
    /// <see cref="LiveSafetyEvery"/>, and the rights and workflow as often.
    /// </summary>
    public async Task TickAsync(CancellationToken ct)
    {
        await HealAsync();
        var live = Mode == StudioSync.Live;
        var now = _time.GetUtcNow();
        var safety = now - _lastSafety >= (live ? LiveSafetyEvery : PollingSafetyEvery);
        if (live && now - _lastCatchUp < LiveSafetyEvery && !safety) return;
        if (await _hidden()) return;
        if (!live || now - _lastCatchUp >= LiveSafetyEvery) await CatchUpAsync(ct);
        if (safety) await NudgeAsync(StudioNudge.Safety);
    }

    /// <summary>
    /// Subscribes again when the channel has said it is connected for <see cref="JoinGrace"/> while the topic is not joined
    /// (a reconnect whose join failed): the new subscription joins on the live connection and its resync makes it live.
    /// </summary>
    private async Task HealAsync()
    {
        if (_disposed || _live is not { State: LiveState.Connected } || _subscription is not { } stale || _joined || Refused is not null)
        {
            _unjoinedSince = null;
            return;
        }
        var now = _time.GetUtcNow();
        _unjoinedSince ??= now;
        if (now - _unjoinedSince < JoinGrace) return;
        _unjoinedSince = null;
        _subscription = null;
        try { await stale.DisposeAsync(); }
        catch (Exception) { /* leaving a topic is best effort */ }
        await JoinAsync(_ct);
    }

    private async Task NudgeAsync(StudioNudge why)
    {
        _lastSafety = _time.GetUtcNow(); // any read of the rights and workflow resets the safety read's clock
        if (Nudged is not { } nudged || _disposed) return;
        try { await nudged(why); }
        catch (Exception e) when (e is not OperationCanceledException) { /* the next nudge or safety read tries again */ }
    }

    /// <summary>Whether a message names the post's workflow rather than a feed row (NewsRoom's and Elsa's).</summary>
    public static bool IsWorkflow(LiveMessage message) =>
        message.Type.StartsWith("newsroom.", StringComparison.Ordinal) || message.Type.StartsWith("elsa.", StringComparison.Ordinal);

    /// <summary>Reads the feed now; when a read is running, once more after it.</summary>
    public Task CatchUpAsync(CancellationToken ct)
    {
        lock (_gate)
        {
            if (_running is { IsCompleted: false } running)
            {
                _again = true;
                return running;
            }
            _running = LoopAsync(ct);
            return _running;
        }
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        await Task.Yield(); // the caller (a hub message, a tick) returns at once; the reads run one after the other
        while (!ct.IsCancellationRequested && !_disposed)
        {
            lock (_gate) _again = false;
            _lastCatchUp = _time.GetUtcNow();
            try { await _catchUp(ct); }
            catch (OperationCanceledException) { return; }
            catch (Exception) { /* the next nudge or tick tries again; the session shows its error */ }
            TimeSpan wait;
            using var waiting = CancellationTokenSource.CreateLinkedTokenSource(ct);
            lock (_gate)
            {
                if (_again) continue;
                if (_awaited > _lastEvent() && _attempt < Retries.Count) wait = Retries[_attempt++];
                else if (_settle)
                {
                    _settle = false;
                    _awaited = 0;
                    wait = SettleDelay;
                }
                else
                {
                    _awaited = 0;
                    return;
                }
                _waiting = waiting;
            }
            try { await _delay(wait, waiting.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { } // a newer message: read now
            catch (OperationCanceledException) { return; }
            finally
            {
                lock (_gate) _waiting = null;
            }
        }
    }

    /// <summary>The feed row a message of the post topic names (<c>{ eventId, type, contentId? }</c>), or null.</summary>
    public static long? EventOf(LiveMessage message) =>
        message.Payload is { ValueKind: System.Text.Json.JsonValueKind.Object } payload && payload.TryGetProperty("eventId", out var id)
            && id.ValueKind == System.Text.Json.JsonValueKind.Number && id.TryGetInt64(out var value)
            ? value
            : null;

    // The channel waits for its handlers, so the reads (and the waits between them) run on their own.
    private Task OnMessageAsync(LiveMessage message)
    {
        if (IsWorkflow(message))
        {
            _ = NudgeAsync(StudioNudge.Workflow); // on its own, like the feed's reads
            return Task.CompletedTask;
        }
        var newer = false;
        if (EventOf(message) is { } id)
        {
            lock (_gate)
            {
                if (id > _awaited)
                {
                    _awaited = id;
                    _attempt = 0;
                    newer = true;
                }
            }
        }
        _ = CatchUpAsync(_ct);
        if (newer)
        {
            lock (_gate) _waiting?.Cancel(); // it must not wait out an older row's long retry
        }
        return Task.CompletedTask;
    }

    private Task OnResyncAsync(LiveResync resync)
    {
        // Joined (first time or after a reconnect) or a gap: read whatever came since the last event read.
        _joined = true;
        Changed?.Invoke();
        lock (_gate) _settle = true; // a row committed just now is still held back, and no message will name it
        _ = CatchUpAsync(_ct);
        _ = NudgeAsync(StudioNudge.Rejoined); // nothing pushed while away is replayed: read the rights and workflow again
        return Task.CompletedTask;
    }

    private Task OnRevokedAsync(string reason)
    {
        Refused = reason;
        _subscription = null; // the channel dropped it
        Changed?.Invoke();
        return Revoked?.Invoke(reason) ?? Task.CompletedTask;
    }

    private void OnStateChanged(LiveState state)
    {
        if (state != LiveState.Connected) _joined = false; // joined again on reconnect: its resync says so
        Changed?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        if (_live is not null) _live.StateChanged -= OnStateChanged;
        var subscription = _subscription;
        _subscription = null;
        if (subscription is not null)
        {
            try { await subscription.DisposeAsync(); }
            catch (Exception) { /* leaving a topic is best effort */ }
        }
    }
}
