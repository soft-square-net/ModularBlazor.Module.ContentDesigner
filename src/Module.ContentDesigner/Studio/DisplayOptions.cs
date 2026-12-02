using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>A display of a field, as the Properties grid's Display row offers it.</summary>
public sealed record DisplayOption(string Key, string Title, bool Published, bool HasDraftChanges)
{
    /// <summary>"Card (card)", with "draft" when it has no published revision yet.</summary>
    public string Label => (Title == Key ? Key : $"{Title} ({Key})") + (Published ? "" : " · " + L["draft"]);
}

/// <summary>
/// The displays of each field (DynamicFields' <c>GET /fields/{key}/displays</c>), loaded once per field when first asked
/// and kept for the studio's visit. What can't be loaded lists nothing; the Display row still shows the placement's own.
/// </summary>
public sealed class DisplayOptions(HttpClient http)
{
    private sealed record Wire(string Key, Dictionary<string, string>? Title, int LatestRevision, bool HasDraftChanges);

    private readonly Dictionary<string, IReadOnlyList<DisplayOption>?> _byField = new(StringComparer.Ordinal);

    /// <summary>Raised when a field's displays arrived.</summary>
    public event Action? Changed;

    /// <summary>The field's displays as far as loaded (empty while loading); asking starts the load.</summary>
    public IReadOnlyList<DisplayOption> For(string field)
    {
        if (_byField.TryGetValue(field, out var known)) return known ?? [];
        _byField[field] = null;
        _ = LoadAsync(field);
        return [];
    }

    private async Task LoadAsync(string field)
    {
        IReadOnlyList<DisplayOption> options = [];
        try
        {
            var list = await http.GetFromJsonAsync<List<Wire>>($"api/dynamicfields/fields/{Uri.EscapeDataString(field)}/displays",
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            options = Options(list ?? []);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException or TaskCanceledException)
        {
            // Nothing to offer: the row keeps the placement's own display and "(field default)".
        }
        _byField[field] = options;
        Changed?.Invoke();
    }

    private static IReadOnlyList<DisplayOption> Options(IEnumerable<Wire> list) =>
        [.. list.Select(w => new DisplayOption(w.Key, TitleOf(w.Title, w.Key), w.LatestRevision > 0, w.HasDraftChanges))
            .OrderBy(o => o.Key == BlockDisplayChoice.DefaultDisplay ? 0 : 1).ThenBy(o => o.Key, StringComparer.Ordinal)];

    /// <summary>The title in the UI's language, else English, else any, else the key.</summary>
    public static string TitleOf(IReadOnlyDictionary<string, string>? title, string key)
    {
        if (title is null || title.Count == 0) return key;
        var language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return title.GetValueOrDefault(language) ?? title.GetValueOrDefault("en") ?? title.Values.First();
    }
}
