using System.Text.Json.Nodes;
using soft.square.net.ContentDesigner.Rendering.Model;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// The studio's mirror of the server's block rights (UseCases/Designs/BlockRights): an edit that adds, changes, moves, hides
/// or removes a block whose template asks for a permission (<c>ads.place</c> for the ad slot), or removes a region that holds
/// one, needs that permission. The server checks every save again; this refuses the edit where the user made it, with the
/// reason, whichever pane they used (toolbox click, drag and drop, Structure, Properties, a module's panel): the studio's one
/// edit door (<see cref="StudioSession.Edit"/>) asks it. It compares the design before and after, as the server does.
/// </summary>
public static class BlockGuard
{
    /// <summary>The reason the edit is refused, or null when it touches no block the caller may not touch.</summary>
    public static string? Refusal(DViews before, DViews after, Func<string, bool>? holds)
    {
        if (holds is null || ReferenceEquals(before, after)) return null;
        var was = Gated(before);
        var now = Gated(after);
        var needed = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (key, (permission, json)) in was)
            if (!now.TryGetValue(key, out var kept) || kept.Json != json) needed.Add(permission);
        foreach (var (key, (permission, _)) in now)
            if (!was.ContainsKey(key)) needed.Add(permission);
        return needed.FirstOrDefault(p => !holds(p)) is { } missing ? Reason(missing) : null;
    }

    /// <summary>Why the caller may not touch a block of a template that asks for <paramref name="permission"/>, in the UI's language.</summary>
    public static string Reason(string permission) => permission == AdSlot.RequiredPermission
        ? L["You need the right to place ads (ads.place) to add, change, move or remove an ad slot."]
        : permission == WidgetArea.RequiredPermission
        ? L["You need the right to place widgets (widgets.place) to add, change, move or remove a widget area."]
        : L["You need the right «{0}» to add, change, move or remove this block.", permission];

    private static Dictionary<string, (string Permission, string Json)> Gated(DViews views)
    {
        var result = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        foreach (var view in Views.All)
            foreach (var placement in views[view].AllPlacements)
                if (placement.Block is { } block && BlockCatalog.RequiredPermission(block.Template) is { } permission)
                    result[$"{view}|{placement.Part}"] = (permission, Canonical(placement, block));
        return result;
    }

    private static string Canonical(DPlacement placement, DBlock block)
    {
        var tokens = string.Join(',', (placement.Tokens ?? new Dictionary<string, string>()).OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => $"{t.Key}={t.Value}"));
        var data = JsonNode.Parse(block.Data.GetRawText())?.ToJsonString() ?? "null";
        return string.Join('|', placement.RegionId, placement.Order, placement.Hidden, placement.Span ?? "", tokens, block.Template, data);
    }
}
