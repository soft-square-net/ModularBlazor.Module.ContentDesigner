using System.Text.Json;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

/// <summary>
/// The rights a block template asks for (<see cref="BlockPartTemplate.RequiredPermission"/>, a permission name such as
/// <c>ads.place</c>; the content designer never references the module that owns it). Adding, changing, moving, hiding or
/// removing a block of such a template, or removing a region that holds one, needs the permission on the post's scopes, on top
/// of the right to arrange. The check compares the saved design with the one sent, so every path that replaces a view's
/// placements (the studio's save, arranging a view) is covered the same way. Applying a template, restoring a revision and
/// forking, linking or re-syncing a view are not edits of one block and need only their usual rights. Importing a design file
/// into a post is: the import asks the same question of the file's design (DesignImporter).
/// </summary>
public static class BlockRights
{
    public static IReadOnlyList<string> AllRequired() =>
        [.. BlockCatalog.Templates.Select(BlockCatalog.Find).Select(t => t?.RequiredPermission).OfType<string>().Distinct(StringComparer.Ordinal)];

    /// <summary>The permissions the caller holds among the ones some template asks for (what the studio mirrors).</summary>
    public static async Task<IReadOnlyList<string>> HeldAsync(DesignRights rights, IReadOnlyCollection<string> scopes, CancellationToken ct)
    {
        var held = new List<string>();
        foreach (var permission in AllRequired())
            if (await rights.HoldsAsync(permission, scopes, ct)) held.Add(permission);
        return held;
    }

    /// <summary>
    /// A refusal (403) when the change from <paramref name="before"/> to <paramref name="after"/> touches a block whose template
    /// asks for a permission the caller does not hold; null when it does not.
    /// </summary>
    public static async ValueTask<Result?> RefuseAsync(DesignRights rights, ContentPost? post, IEnumerable<(string View, IReadOnlyList<Placement> Placements)> before,
        IEnumerable<(string View, IReadOnlyList<Placement> Placements)> after, CancellationToken ct)
    {
        var was = Gated(before);
        var now = Gated(after);
        var needed = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (key, (permission, json)) in was)
            if (!now.TryGetValue(key, out var kept) || kept.Json != json) needed.Add(permission);
        foreach (var (key, (permission, _)) in now)
            if (!was.ContainsKey(key)) needed.Add(permission);
        if (needed.Count == 0) return null;

        IReadOnlyList<string> scopes = post is null ? [] : DesignRights.ScopesOf(post);
        foreach (var permission in needed)
            if (!await rights.HoldsAsync(permission, scopes, ct)) return Result.Forbidden(Refusal(permission));
        return null;
    }

    /// <summary>Why the caller may not touch the block, in the request's language (Arabic for the ad slot's permission).</summary>
    public static string Refusal(string permission) => permission == AdSlot.RequiredPermission
        ? Texts.T("You need the right to place ads ({0}) to add, change, move or remove an ad slot.", permission)
        : Texts.T("You need the right «{0}» to add, change, move or remove this block.", permission);

    private static Dictionary<string, (string Permission, string Json)> Gated(IEnumerable<(string View, IReadOnlyList<Placement> Placements)> views)
    {
        var result = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        foreach (var (view, placements) in views)
            foreach (var placement in placements)
                if (placement.Block is { } block && BlockCatalog.RequiredPermission(block.Template) is { } permission)
                    result[$"{view}|{placement.Part}"] = (permission, Canonical(placement, block));
        return result;
    }

    /// <summary>
    /// What a placement of a gated block is, as text that does not depend on how it was written down: where it is, whether it
    /// shows, its span and tokens, and its template and data (the data compacted). A design that was saved (checked and migrated)
    /// and the same one sent by the studio compare equal.
    /// </summary>
    private static string Canonical(Placement placement, BlockPart block)
    {
        var tokens = string.Join(',', (placement.Tokens ?? new Dictionary<string, string>()).OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => $"{t.Key}={t.Value}"));
        var data = System.Text.Json.Nodes.JsonNode.Parse(block.Data.GetRawText())?.ToJsonString() ?? "null";
        return string.Join('|', placement.RegionId, placement.Order, placement.Hidden, placement.Span ?? "", tokens, block.Template, data);
    }

    /// <summary>The placements of every view of a design, as <see cref="RefuseAsync"/> reads them.</summary>
    public static IEnumerable<(string View, IReadOnlyList<Placement> Placements)> Of(DesignViews views) =>
        ViewKinds.All.Select(v => (v.Key(), (IReadOnlyList<Placement>)views[v].AllPlacements));
}
