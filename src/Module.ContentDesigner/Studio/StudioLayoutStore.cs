using System.Text;
using System.Text.Json;
using soft.square.net.ModularBlazor.Abstractions.Preferences;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// The new studio's dock layout, kept per user in <see cref="IUserPreferences"/> (module <c>contentdesigner</c>, key
/// <c>studio.layout/{workspace}</c>), after each change, debounced to about a second. The browser's storage is the offline
/// fallback and is the dock's own (its <c>storageKey</c>): a value that does not fit, or a server that does not answer,
/// leaves the layout there. The workspace is <c>writer</c>, <c>editor</c>, <c>designer</c> or <c>admin</c> (StudioWorkspaces); <c>default</c> is what S1 used.
/// </summary>
public sealed class StudioLayoutStore(IUserPreferences? preferences, TimeProvider? clock = null) : IAsyncDisposable
{
    public const string DefaultWorkspace = "default";

    /// <summary>How long the layout must stand still before it is kept.</summary>
    public static readonly TimeSpan Debounce = TimeSpan.FromSeconds(1);

    /// <summary>A value is at most 16 KiB of JSON (the platform's limit for a preference).</summary>
    public const int MaxBytes = UserPreferenceLimits.MaxValueBytes;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private CancellationTokenSource? _pending;
    private Task _running = Task.CompletedTask;
    private (string Workspace, string Layout)? _latest;

    public static string Key(string workspace) => $"studio.layout/{workspace}";

    /// <summary>Whether a layout fits a preference.</summary>
    public static bool Fits(string layoutJson) => Encoding.UTF8.GetByteCount(layoutJson) <= MaxBytes;

    /// <summary>The saved layout's JSON, or null when there is none (or the service is not there or does not answer).</summary>
    public async Task<string?> LoadAsync(string workspace = DefaultWorkspace, CancellationToken ct = default)
    {
        if (preferences is null) return null;
        try { return await preferences.GetAsync(StudioChoice.Module, Key(workspace), ct) is { ValueKind: JsonValueKind.Object } layout ? layout.GetRawText() : null; }
        catch (Exception e) when (e is not OperationCanceledException) { return null; }
    }

    /// <summary>Keeps the layout now. False when it does not fit, is not a layout, or the server did not keep it.</summary>
    public async Task<bool> SaveAsync(string layoutJson, string workspace = DefaultWorkspace, CancellationToken ct = default)
    {
        if (preferences is null || !Fits(layoutJson)) return false;
        try
        {
            using var document = JsonDocument.Parse(layoutJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return false;
            await preferences.SetAsync(StudioChoice.Module, Key(workspace), document.RootElement.Clone(), ct);
            return true;
        }
        catch (Exception e) when (e is JsonException or UserPreferenceException or ArgumentException) { return false; }
    }

    /// <summary>The layout changed: keep it once it has stood still for <see cref="Debounce"/> (the last one wins).</summary>
    public void Changed(string layoutJson, string workspace = DefaultWorkspace)
    {
        if (preferences is null) return;
        _latest = (workspace, layoutJson);
        _pending?.Cancel();
        var cts = _pending = new CancellationTokenSource();
        _running = RunAsync(cts.Token);
    }

    private async Task RunAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(Debounce, _clock, ct);
            if (_latest is { } latest)
            {
                _latest = null;
                await SaveAsync(latest.Layout, latest.Workspace, CancellationToken.None);
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Waits for the keep that is due (tests, and leaving the page).</summary>
    public Task SettledAsync() => _running;

    /// <summary>Drops the saved layout and any keep still waiting (Reset layout): the next visit starts from the default.</summary>
    public async Task ResetAsync(string workspace = DefaultWorkspace)
    {
        _pending?.Cancel();
        _latest = null;
        if (preferences is null) return;
        try { await preferences.SetAsync(StudioChoice.Module, Key(workspace), null); }
        catch (Exception e) when (e is UserPreferenceException or ArgumentException) { }
    }

    /// <summary>What is waiting is kept at once (leaving the page, or a workspace).</summary>
    public async Task FlushAsync()
    {
        _pending?.Cancel();
        if (_latest is { } latest)
        {
            _latest = null;
            await SaveAsync(latest.Layout, latest.Workspace, CancellationToken.None);
        }
    }

    /// <summary>Leaving the page: what is waiting is kept at once.</summary>
    public async ValueTask DisposeAsync() => await FlushAsync();
}
