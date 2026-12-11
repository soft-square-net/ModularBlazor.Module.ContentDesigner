using soft.square.net.ModularBlazor.Abstractions.Preferences;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// Which studio opens: the classic one or the new one (new studio layout plan, S1). The tenant's «الاستوديو الجديد» setting
/// (<c>off</c>, <c>on</c>, <c>new-users</c>, from <c>GET /studio-settings</c>) says whether the new studio is offered and for
/// whom it is the default; the user's own toggle (<see cref="IUserPreferences"/>, module <c>contentdesigner</c>, key
/// <c>studio.mode</c>: <c>classic</c> or <c>new</c>) says what they chose. The new studio has its own route next to the
/// classic one, which does not change.
/// </summary>
public static class StudioChoice
{
    /// <summary>The preferences module (<see cref="UserPreferenceLimits.IsValidModule"/>).</summary>
    public const string Module = "contentdesigner";

    /// <summary>The user's toggle: <see cref="Classic"/> or <see cref="New"/>; unset until they choose.</summary>
    public const string ModeKey = "studio.mode";

    /// <summary>True once the user has opened the classic studio, under the <c>new-users</c> setting (they are not new users).</summary>
    public const string ClassicSeenKey = "studio.classic-seen";

    public const string Classic = "classic";
    public const string New = "new";

    public const string OffSetting = "off";
    public const string OnSetting = "on";
    public const string NewUsersSetting = "new-users";

    public static string ClassicRoute(int postId) => $"contentdesigner/studio/{postId.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    public static string NewRoute(int postId) => $"contentdesigner/studio-new/{postId.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    /// <summary>The setting offers the new studio (the toggle is shown and its route opens).</summary>
    public static bool Offered(string? setting) => setting is OnSetting or NewUsersSetting;

    /// <summary>
    /// Whether the new studio opens for a user. <c>off</c>: never. <c>on</c>: unless they chose the classic one.
    /// <c>new-users</c>: when they chose it, or chose nothing and have never opened the classic studio.
    /// </summary>
    public static bool UseNew(string? setting, string? mode, bool classicSeen) => setting switch
    {
        OnSetting => mode != Classic,
        NewUsersSetting => mode == New || (mode is null && !classicSeen),
        _ => false
    };

    public static string RouteFor(int postId, string? setting, string? mode, bool classicSeen) =>
        UseNew(setting, mode, classicSeen) ? NewRoute(postId) : ClassicRoute(postId);
}

/// <summary>
/// Reads the tenant's setting and the user's toggle, and says where a post opens. Every failure leaves the classic studio:
/// a missing server, no preferences service or a refused call never keep a user out of the studio.
/// </summary>
public sealed class StudioChooser(Func<ContentDesignerClient> api, IUserPreferences? preferences)
{
    public async Task<string> SettingAsync(CancellationToken ct = default)
    {
        try { return (await api().GetStudioSettingsAsync(ct)).NewStudio ?? StudioChoice.OffSetting; }
        catch (Exception e) when (e is not OperationCanceledException) { return StudioChoice.OffSetting; }
    }

    public async Task<string?> ModeAsync(CancellationToken ct = default)
    {
        if (preferences is null) return null;
        try { return await preferences.GetAsync<string>(StudioChoice.Module, StudioChoice.ModeKey, ct); }
        catch (Exception e) when (e is not OperationCanceledException) { return null; }
    }

    public async Task<bool> ClassicSeenAsync(CancellationToken ct = default)
    {
        if (preferences is null) return false;
        try { return await preferences.GetAsync<bool>(StudioChoice.Module, StudioChoice.ClassicSeenKey, ct); }
        catch (Exception e) when (e is not OperationCanceledException) { return false; }
    }

    /// <summary>The route a post opens at, for this tenant and this user.</summary>
    public async Task<string> RouteAsync(int postId, CancellationToken ct = default)
    {
        var setting = await SettingAsync(ct);
        if (!StudioChoice.Offered(setting)) return StudioChoice.ClassicRoute(postId);
        return StudioChoice.RouteFor(postId, setting, await ModeAsync(ct), await ClassicSeenAsync(ct));
    }

    /// <summary>The user's toggle. False when it could not be kept (the choice still holds for this visit).</summary>
    public async Task<bool> SetModeAsync(string mode, CancellationToken ct = default) =>
        await TrySetAsync(StudioChoice.ModeKey, mode, ct);

    /// <summary>Under <c>new-users</c>: this user has used the classic studio, so the new one is no longer their default.</summary>
    public async Task MarkClassicSeenAsync(CancellationToken ct = default)
    {
        if (!await ClassicSeenAsync(ct)) await TrySetAsync(StudioChoice.ClassicSeenKey, true, ct);
    }

    private async Task<bool> TrySetAsync<T>(string key, T value, CancellationToken ct)
    {
        if (preferences is null) return false;
        try
        {
            await preferences.SetAsync(StudioChoice.Module, key, value, ct);
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException) { return false; }
    }
}
