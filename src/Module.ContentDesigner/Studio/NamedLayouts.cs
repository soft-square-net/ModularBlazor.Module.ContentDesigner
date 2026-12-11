using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using soft.square.net.ModularBlazor.Abstractions.Preferences;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// The user's named layouts (new studio layout plan, S5): «احفظ التخطيط باسم…». Per user and workspace, in
/// <see cref="IUserPreferences"/> (module <c>contentdesigner</c>) under <c>studio.layout/{workspace}/{name}</c>. A preference
/// key allows only ASCII letters, digits and <c>. _ : / -</c>, so a name in plain ASCII is the key as it is and any other
/// name (an Arabic one) is the key <c>n-{hash}</c>; the value is <c>{ "name": …, "layout": { … } }</c>, so the name is
/// always shown as typed. Bounded: at most <see cref="MaxNames"/> per workspace, a name of at most <see cref="MaxNameLength"/>
/// characters, a value of at most 16 KiB. Saving under a name that exists replaces it.
/// </summary>
public sealed class NamedLayouts(IUserPreferences? preferences)
{
    public const int MaxNames = 10;
    public const int MaxNameLength = 40;

    public static string Prefix(string workspace) => $"{StudioLayoutStore.Key(workspace)}/";

    /// <summary>The name as it is kept: trimmed, one space between words; null when it is empty or too long.</summary>
    public static string? Clean(string? name)
    {
        var cleaned = string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return cleaned.Length is > 0 and <= MaxNameLength ? cleaned : null;
    }

    /// <summary>The preference key of a name: the name itself when it is plain ASCII, else <c>n-</c> and a hash of it.</summary>
    public static string Key(string workspace, string name)
    {
        var clean = Clean(name) ?? throw new ArgumentException("A layout name is 1 to 40 characters.", nameof(name));
        var ascii = clean.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');
        var slug = ascii ? clean : "n-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(clean.ToUpperInvariant())))[..16].ToLowerInvariant();
        return Prefix(workspace) + slug;
    }

    /// <summary>The names the user has saved for the workspace, in name order.</summary>
    public async Task<IReadOnlyList<string>> ListAsync(string workspace, CancellationToken ct = default)
    {
        if (preferences is null) return [];
        try
        {
            var prefix = Prefix(workspace);
            var all = await preferences.GetAllAsync(StudioChoice.Module, ct);
            return [.. all.Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal) && Read(p.Value) is not null)
                .Select(p => Read(p.Value)!.Value.Name).Order(StringComparer.CurrentCultureIgnoreCase)];
        }
        catch (Exception e) when (e is not OperationCanceledException) { return []; }
    }

    /// <summary>The layout saved under the name (the dock's JSON), or null.</summary>
    public async Task<string?> LoadAsync(string workspace, string name, CancellationToken ct = default)
    {
        if (preferences is null || Clean(name) is null) return null;
        try { return await preferences.GetAsync(StudioChoice.Module, Key(workspace, name), ct) is { } value ? Read(value)?.Layout : null; }
        catch (Exception e) when (e is not OperationCanceledException) { return null; }
    }

    public enum SaveResult { Saved, BadName, TooMany, TooLarge, NotKept, ActingAs }

    /// <summary>What became of a delete: the platform refuses a member's settings to someone acting as them.</summary>
    public enum DeleteResult { Deleted, NotKept, ActingAs }

    /// <summary>Keeps the layout under the name; a new name is refused beyond <see cref="MaxNames"/>.</summary>
    public async Task<SaveResult> SaveAsync(string workspace, string name, string layoutJson, CancellationToken ct = default)
    {
        if (preferences is null) return SaveResult.NotKept;
        if (Clean(name) is not { } clean) return SaveResult.BadName;
        JsonElement layout;
        try
        {
            using var document = JsonDocument.Parse(layoutJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return SaveResult.NotKept;
            layout = document.RootElement.Clone();
        }
        catch (JsonException) { return SaveResult.NotKept; }

        var value = JsonSerializer.SerializeToElement(new Dictionary<string, JsonElement> { ["name"] = JsonSerializer.SerializeToElement(clean), ["layout"] = layout });
        if (Encoding.UTF8.GetByteCount(value.GetRawText()) > UserPreferenceLimits.MaxValueBytes) return SaveResult.TooLarge;
        var names = await ListAsync(workspace, ct);
        if (names.Count >= MaxNames && !names.Contains(clean, StringComparer.OrdinalIgnoreCase)) return SaveResult.TooMany;
        try
        {
            // TrySetAsync says whether the server kept it, and takes a refused value back out of the memory copy: the name must
            // not appear in the list of layouts as if it were saved (S8 G1).
            var written = await preferences.TrySetAsync(StudioChoice.Module, Key(workspace, clean), value, ct);
            return written.Status switch
            {
                PreferenceWriteStatus.ActingAsAnotherMember => SaveResult.ActingAs,
                _ when written.Refused => SaveResult.NotKept,
                _ => SaveResult.Saved,
            };
        }
        catch (Exception e) when (e is UserPreferenceException or ArgumentException) { return SaveResult.NotKept; }
    }

    public async Task<bool> DeleteAsync(string workspace, string name, CancellationToken ct = default) =>
        await TryDeleteAsync(workspace, name, ct) == DeleteResult.Deleted;

    /// <summary>Deletes the layout and says why not when the platform refused (it stays in the list then).</summary>
    public async Task<DeleteResult> TryDeleteAsync(string workspace, string name, CancellationToken ct = default)
    {
        if (preferences is null || Clean(name) is null) return DeleteResult.NotKept;
        try
        {
            var written = await preferences.TrySetAsync<string>(StudioChoice.Module, Key(workspace, name), null, ct);
            return written.Status switch
            {
                PreferenceWriteStatus.ActingAsAnotherMember => DeleteResult.ActingAs,
                _ when written.Refused => DeleteResult.NotKept,
                _ => DeleteResult.Deleted,
            };
        }
        catch (Exception e) when (e is UserPreferenceException or ArgumentException) { return DeleteResult.NotKept; }
    }

    private static (string Name, string Layout)? Read(JsonElement value) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
        && value.TryGetProperty("layout", out var layout) && layout.ValueKind == JsonValueKind.Object
            ? (name.GetString()!, layout.GetRawText()) : null;
}
