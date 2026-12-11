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
    /// The saved layout with a panel it lacks added (the merge rule of the studio research, §4: a new pane appears in a
    /// layout saved before it, without a new layout key): first in the group that holds <paramref name="besideKey"/>, else
    /// in the first group. Null when there is nothing to write: the layout has the panel (in a group or on an auto-hide
    /// strip: the user put it there), has no group, or is not a layout.
    /// </summary>
    public static string? AddMissing(string? saved, string key, string title, string? besideKey)
    {
        if (string.IsNullOrWhiteSpace(saved)) return null;
        try
        {
            if (JsonNode.Parse(saved) is not JsonObject layout || Panels(layout).Any(p => KeyOf(p) == key)) return null;
            var groups = Groups(layout).ToList();
            var group = groups.FirstOrDefault(g => g["panels"] is JsonArray panels && panels.Any(p => KeyOf(p) == besideKey)) ?? groups.FirstOrDefault();
            if (group?["panels"] is not JsonArray list) return null;
            list.Insert(0, new JsonObject { ["key"] = key, ["title"] = title });
            return layout.ToJsonString();
        }
        catch (JsonException) { return null; }
    }

    private static string? KeyOf(JsonNode? panel) =>
        panel is JsonObject at && at["key"] is JsonValue value && value.TryGetValue<string>(out var key) ? key : null;

    /// <summary>Every panel of a layout: in its groups and on its auto-hide strips.</summary>
    private static IEnumerable<JsonNode?> Panels(JsonNode? node)
    {
        if (node is JsonArray list)
        {
            foreach (var item in list)
                foreach (var panel in Panels(item)) yield return panel;
        }
        else if (node is JsonObject at)
        {
            if (at["key"] is JsonValue) yield return at;
            foreach (var (property, child) in at)
                if (property != "state")
                    foreach (var panel in Panels(child)) yield return panel;
        }
    }

    private static IEnumerable<JsonObject> Groups(JsonNode? node)
    {
        if (node is JsonArray list)
        {
            foreach (var item in list)
                foreach (var group in Groups(item)) yield return group;
        }
        else if (node is JsonObject at)
        {
            if (at["type"] is JsonValue type && type.TryGetValue<string>(out var kind) && kind == "group" && at["panels"] is JsonArray) yield return at;
            foreach (var (property, child) in at)
                if (property is not "state" and not "panels")
                    foreach (var group in Groups(child)) yield return group;
        }
    }

    /// <summary><see cref="AddMissing"/> on the layout the browser keeps under <paramref name="storageKey"/> (best effort).</summary>
    public static async Task AddMissingSavedAsync(IJSRuntime js, string storageKey, string key, string title, string? besideKey)
    {
        try
        {
            if (AddMissing(await js.InvokeAsync<string?>("localStorage.getItem", storageKey), key, title, besideKey) is { } layout)
                await js.InvokeVoidAsync("localStorage.setItem", storageKey, layout);
        }
        catch (JSException) { }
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
