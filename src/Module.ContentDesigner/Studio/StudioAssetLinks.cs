using System.Net;
using System.Net.Http.Json;
using soft.square.net.ContentDesigner.Rendering.Model;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>Storage's short-lived link to a file (<c>DownloadLink</c>).</summary>
public sealed record StudioLink(Uri Url, DateTimeOffset ExpiresAt);

/// <summary>What Storage answered: a link, or none (<see cref="Refused"/>: it will not give one to this user now).</summary>
public sealed record StudioLinkAnswer(StudioLink? Link, bool Refused = false);

/// <summary>
/// The files the studio's canvas and library preview show. An <c>&lt;img&gt;</c> sends no access token, so each file gets
/// Storage's short-lived link (<c>GET /api/storage/items/{id}/link?inline=true</c>), asked with the signed-in user's own
/// token: they see what they may read in Storage, and nothing more.
/// <para>A link is a key anyone holding it can use until it expires, so it lives here only: it goes into the render
/// settings of the pages shown in this browser (<see cref="RenderSettings.Resolve"/>), never into the session's
/// document, the views, a value, or anything sent to the server.</para>
/// <para>Rendering asks <see cref="Resolve"/>, which answers at once (a placeholder while the link is on its way) and
/// raises <see cref="Changed"/> when the page should render again: a link arrived, or one on show is about to expire.</para>
/// </summary>
public sealed class StudioAssetLinks : IDisposable
{
    /// <summary>How long before a link expires it is asked again.</summary>
    internal static readonly TimeSpan Margin = TimeSpan.FromMinutes(1);

    /// <summary>The least and most a link is reused, whatever its expiry says (the browser's clock may be off).</summary>
    internal static readonly TimeSpan Shortest = TimeSpan.FromMinutes(1);
    internal static readonly TimeSpan Longest = TimeSpan.FromMinutes(9);

    /// <summary>After a refusal, how long before it is asked again (rights change: a shift may have started).</summary>
    internal static readonly TimeSpan RefusedFor = TimeSpan.FromMinutes(1);

    /// <summary>After a failure that may pass (no answer, a virus check still running), the wait before asking again.</summary>
    internal static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(30);

    /// <summary>The picture shown while a link is on its way.</summary>
    public static readonly string Waiting = Picture("");

    /// <summary>The picture shown for a file this user gets no link to.</summary>
    public static readonly string Unavailable = Picture("<path d='M60 30l40 30M100 30l-40 30' stroke='%23888' stroke-width='4'/>");

    private sealed class Entry
    {
        public StudioLink? Link;
        public bool Refused;
        public bool Asking;
        public DateTimeOffset Due;
        public ITimer? Timer;
    }

    private readonly Func<Guid, CancellationToken, Task<StudioLinkAnswer>> _ask;
    private readonly TimeProvider _clock;
    private readonly Dictionary<Guid, Entry> _entries = [];
    private readonly CancellationTokenSource _closed = new();

    public StudioAssetLinks(Func<Guid, CancellationToken, Task<StudioLinkAnswer>> ask, TimeProvider? clock = null)
    {
        _ask = ask;
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>Render the pages again.</summary>
    public event Action? Changed;

    /// <summary>Whether a file asked for gets no link.</summary>
    public bool AnyRefused { get { lock (_entries) return _entries.Values.Any(e => e.Refused); } }

    /// <summary>
    /// What to show for an asset, or null when it is not a Storage file id (the render settings' own address then).
    /// </summary>
    public RenderAsset? Resolve(string id)
    {
        if (!Guid.TryParseExact(id, "D", out var file) || _closed.IsCancellationRequested) return null;
        Entry entry;
        bool ask;
        lock (_entries)
        {
            if (!_entries.TryGetValue(file, out entry!)) _entries[file] = entry = new Entry();
            ask = !entry.Asking && _clock.GetUtcNow() >= entry.Due;
            if (ask) entry.Asking = true;
        }
        if (ask) _ = AskAsync(file, entry);
        lock (_entries)
        {
            // A link about to be renewed still shows: no flash while the new one is on its way.
            if (entry.Link is { } link && (!entry.Asking || link.ExpiresAt > _clock.GetUtcNow())) return new RenderAsset(link.Url.AbsoluteUri);
            return new RenderAsset(entry.Refused ? Unavailable : Waiting);
        }
    }

    private async Task AskAsync(Guid file, Entry entry)
    {
        await Task.Yield(); // never change anything while the page is still being rendered
        StudioLinkAnswer answer;
        try
        {
            answer = await _ask(file, _closed.Token);
        }
        catch (Exception) // no token, no network: try again later
        {
            answer = new StudioLinkAnswer(null);
        }
        if (_closed.IsCancellationRequested) return;

        bool changed;
        lock (_entries)
        {
            var now = _clock.GetUtcNow();
            var before = (entry.Link?.Url, entry.Refused);
            TimeSpan wait;
            var wake = true;
            if (answer.Link is { } link)
            {
                entry.Link = link;
                entry.Refused = false;
                var left = link.ExpiresAt - now - Margin;
                wait = left < Shortest ? Shortest : left > Longest ? Longest : left;
            }
            else if (answer.Refused)
            {
                entry.Link = null; // the right is gone: so is the picture
                entry.Refused = true;
                wait = RefusedFor;
                wake = false; // asked again the next time the page renders after that
            }
            else
            {
                if (entry.Link is { } old && old.ExpiresAt <= now) entry.Link = null;
                wait = RetryAfter;
            }
            entry.Due = now + wait;
            entry.Asking = false;
            entry.Timer?.Dispose();
            entry.Timer = wake ? _clock.CreateTimer(_ => Wake(), null, wait, Timeout.InfiniteTimeSpan) : null;
            changed = before != (entry.Link?.Url, entry.Refused);
        }
        if (changed) Changed?.Invoke();
    }

    /// <summary>A link is due: render again, and the files still on show ask for theirs.</summary>
    private void Wake()
    {
        if (!_closed.IsCancellationRequested) Changed?.Invoke();
    }

    public void Dispose()
    {
        if (_closed.IsCancellationRequested) return;
        _closed.Cancel();
        lock (_entries)
        {
            foreach (var entry in _entries.Values) entry.Timer?.Dispose();
            _entries.Clear();
        }
    }

    /// <summary>
    /// Asks Storage through the host's API client, which carries the user's token and tenant. A link the module signed
    /// itself (files on the server's disk: <c>/api/storage/links/{token}</c>) names the host the API was reached on,
    /// which behind a gateway can be one the browser cannot reach, so it is taken from the API's own address. A link of
    /// another store (S3) is left exactly as it is: its signature covers the host.
    /// </summary>
    public static Func<Guid, CancellationToken, Task<StudioLinkAnswer>> FromStorage(Func<HttpClient> client) => async (file, ct) =>
    {
        var http = client();
        using var response = await http.GetAsync($"api/storage/items/{file:D}/link?inline=true", ct);
        if (!response.IsSuccessStatusCode)
            return new StudioLinkAnswer(null, Refused: response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound);
        var link = await response.Content.ReadFromJsonAsync<StudioLink>(ct);
        if (link?.Url is not { IsAbsoluteUri: true } url || url.Scheme is not ("http" or "https")) return new StudioLinkAnswer(null, Refused: true);
        return new StudioLinkAnswer(link with { Url = OnApi(url, http.BaseAddress) });
    };

    private const string SignedLinks = "/api/storage/links/";

    internal static Uri OnApi(Uri link, Uri? api) =>
        api is not null && link.AbsolutePath.StartsWith(SignedLinks, StringComparison.Ordinal)
            ? new Uri(api, link.PathAndQuery.TrimStart('/'))
            : link;

    private static string Picture(string mark) =>
        "data:image/svg+xml,<svg xmlns='http://www.w3.org/2000/svg' width='160' height='90' viewBox='0 0 160 90'><rect width='160' height='90' fill='%23888' fill-opacity='.18'/>"
        + mark + "</svg>";
}
