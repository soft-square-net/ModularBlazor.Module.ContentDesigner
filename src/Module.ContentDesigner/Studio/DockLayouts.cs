using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.JSInterop;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// MudDock saves each tab's title with its layout and, loading it, prefers the saved title to the definition's. So a
/// layout saved in one language would keep its tabs in that language: before the dock reads it, the saved titles are
/// replaced by today's.
/// </summary>
public static class DockLayouts
{
    /// <summary>
    /// The saved layout with each known panel's title (by its key) replaced; null when there is nothing to write: no
    /// title differs, or the text is not a layout.
    /// </summary>
    public static string? Retitle(string? saved, IReadOnlyDictionary<string, string> titles)
    {
        if (string.IsNullOrWhiteSpace(saved)) return null;
        try
        {
            var layout = JsonNode.Parse(saved);
            return Walk(layout, titles) ? layout!.ToJsonString() : null;
        }
        catch (JsonException) { return null; }
    }

    private static bool Walk(JsonNode? node, IReadOnlyDictionary<string, string> titles)
    {
        var changed = false;
        if (node is JsonArray list)
        {
            foreach (var item in list) changed |= Walk(item, titles);
        }
        else if (node is JsonObject at)
        {
            // A panel is what has a key: splits and groups have none.
            if (at["key"] is JsonValue key && key.TryGetValue<string>(out var name) && titles.TryGetValue(name, out var title)
                && !(at["title"] is JsonValue old && old.TryGetValue<string>(out var shown) && shown == title))
            {
                at["title"] = title;
                changed = true;
            }
            foreach (var (property, child) in at.ToList())
                if (property != "state") changed |= Walk(child, titles); // a panel's state is its own
        }
        return changed;
    }

    /// <summary>
    /// Retitles the layout the browser keeps under <paramref name="storageKey"/>. Best effort: a browser that gives no
    /// storage leaves the titles as they were saved.
    /// </summary>
    public static async Task RetitleSavedAsync(IJSRuntime js, string storageKey, IReadOnlyDictionary<string, string> titles)
    {
        try
        {
            if (Retitle(await js.InvokeAsync<string?>("localStorage.getItem", storageKey), titles) is { } layout)
                await js.InvokeVoidAsync("localStorage.setItem", storageKey, layout);
        }
        catch (JSException) { }
    }
}
