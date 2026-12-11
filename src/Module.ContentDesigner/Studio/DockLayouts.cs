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

    /// <summary>
    /// The saved layout brought in step with the panes on offer now (the merge on load of the new studio: no layout key to
    /// bump). A pane the catalog has and the layout lacks is added to a group of its declared <c>Area</c> (a document to the
    /// group of documents), next to the panes it follows in catalog order, or first; a pane the layout has and the catalog no
    /// longer offers is dropped. <see cref="LayoutMerge.Json"/> is null when nothing changes (or the text is not a layout).
    /// Panes the user moved, closed or put on a strip stay where they are. <paramref name="known"/> (S7 D7) is the pane ids the
    /// layout was saved with (<see cref="KnownOf"/>): a pane in it that the layout lacks was closed on purpose and is not added
    /// again; only an id that was not known is a new pane. Null (a layout saved before the list) adds every missing pane.
    /// </summary>
    public static LayoutMerge Merge(string? saved, IReadOnlyList<LayoutPane> catalog, IReadOnlyCollection<string>? known = null)
    {
        if (string.IsNullOrWhiteSpace(saved)) return new(null, [], []);
        try
        {
            if (JsonNode.Parse(saved) is not JsonObject layout) return new(null, [], []);
            var offered = catalog.ToDictionary(p => p.Key, StringComparer.Ordinal);
            var dropped = new List<string>();
            foreach (var group in Groups(layout).ToList())
            {
                if (group["panels"] is not JsonArray panels) continue;
                foreach (var panel in panels.ToList())
                    if (KeyOf(panel) is { } key && !offered.ContainsKey(key))
                    {
                        panels.Remove(panel);
                        dropped.Add(key);
                    }
            }

            var present = Panels(layout).Select(KeyOf).OfType<string>().ToHashSet(StringComparer.Ordinal);
            var added = new List<string>();
            foreach (var pane in catalog.Where(p => !present.Contains(p.Key) && known?.Contains(p.Key) != true))
            {
                var groups = Groups(layout["root"]).Where(g => g["panels"] is JsonArray).ToList();
                if (groups.Count == 0) groups = [.. Groups(layout).Where(g => g["panels"] is JsonArray)];
                if (groups.Count == 0) break;
                bool Same(JsonNode? other) => KeyOf(other) is { } k && offered.TryGetValue(k, out var o) && (pane.Document ? o.Document : !o.Document && o.Area == pane.Area);
                var group = groups.FirstOrDefault(g => ((JsonArray)g["panels"]!).Any(Same))
                    ?? (pane.Document ? null : groups.FirstOrDefault(g => !((JsonArray)g["panels"]!).Any(p => KeyOf(p) is { } k && offered.TryGetValue(k, out var o) && o.Document)))
                    ?? groups[0];
                var list = (JsonArray)group["panels"]!;
                // After the last pane that comes before it in the catalog; first when none does.
                var index = catalog.ToList().FindIndex(p => p.Key == pane.Key);
                var at = 0;
                for (var i = 0; i < list.Count; i++)
                    if (KeyOf(list[i]) is { } k && catalog.ToList().FindIndex(p => p.Key == k) is var position and >= 0 && position < index) at = i + 1;
                if (pane.Reveal)
                {
                    // A pane that must be seen on arrival (the Writer's task rail) is the group's active tab.
                    list.Insert(at, new JsonObject { ["id"] = pane.Key, ["key"] = pane.Key, ["title"] = pane.Title });
                    group["activeId"] = pane.Key;
                }
                else list.Insert(at, new JsonObject { ["key"] = pane.Key, ["title"] = pane.Title });
                present.Add(pane.Key);
                added.Add(pane.Key);
            }
            return added.Count == 0 && dropped.Count == 0 ? new(null, [], []) : new(layout.ToJsonString(), added, dropped);
        }
        catch (JsonException) { return new(null, [], []); }
    }

    /// <summary>The pane ids a saved layout was written with (<c>known</c> beside its <c>root</c>), or null when it has no list.</summary>
    public static IReadOnlySet<string>? KnownOf(string? saved)
    {
        if (string.IsNullOrWhiteSpace(saved)) return null;
        try
        {
            if (JsonNode.Parse(saved) is not JsonObject layout || layout["known"] is not JsonArray list) return null;
            return list.Select(n => n is JsonValue v && v.TryGetValue<string>(out var id) ? id : null).OfType<string>().ToHashSet(StringComparer.Ordinal);
        }
        catch (JsonException) { return null; }
    }

    /// <summary>The layout with its list of known pane ids set (the dock ignores a property it does not know, so the list rides with the layout).</summary>
    public static string WithKnown(string layout, IEnumerable<string> ids)
    {
        try
        {
            if (JsonNode.Parse(layout) is not JsonObject at) return layout;
            at["known"] = new JsonArray([.. ids.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(id => (JsonNode?)JsonValue.Create(id))]);
            return at.ToJsonString();
        }
        catch (JsonException) { return layout; }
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

/// <summary>A pane the studio offers: its dock id, title, declared area (<c>left</c>, <c>right</c>, <c>bottom</c>) and whether it is a document tab.
/// <paramref name="Reveal"/>: when the merge adds it, it becomes the active tab of its group.</summary>
public sealed record LayoutPane(string Key, string Title, string? Area, bool Document, bool Reveal = false);

/// <summary>The result of <see cref="DockLayouts.Merge"/>: the merged layout (null when unchanged), and the panes added and dropped.</summary>
public sealed record LayoutMerge(string? Json, IReadOnlyList<string> Added, IReadOnlyList<string> Dropped);
