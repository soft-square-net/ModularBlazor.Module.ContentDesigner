using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;

/// <summary>
/// Brings views to schema 2 (<see cref="DesignViews.CurrentSchema"/>, the independent views plan, 2026-12-11), lazily and
/// idempotently, in the style of <see cref="PageColors.Migrate"/>. It runs when views are read from the database, when
/// a draft is saved, when a revision is restored and when a design file is imported (<see cref="DesignViews.Checked"/>
/// calls it), so no stored design needs a one-time pass.
/// <list type="bullet">
/// <item>A view that <see cref="ViewDesign.InheritsFrom"/> X becomes <c>{ mode: Linked, base: X }</c>.</item>
/// <item>Mobile, with its own design, becomes <c>{ mode: Own }</c> with no base.</item>
/// <item>Any other view with its own design becomes <c>{ mode: Own, base: Mobile, baseVersion: VersionOf(Mobile) }</c>.</item>
/// <item>An Own view with a base but no base version (a copy the studio made while editing) gets the base's version now.</item>
/// <item><see cref="ViewDesign.InheritsFrom"/> is kept in step: a Linked view's base, else null (written for one release).</item>
/// </list>
/// The arrangement itself never changes, so the published HTML stays the same.
/// </summary>
public static class ViewsMigration
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The number of hex digits of a <see cref="VersionOf"/> hash (64 bits).</summary>
    public const int VersionLength = 16;

    /// <summary>Whether the views need <see cref="Migrate"/>.</summary>
    public static bool Needs(DesignViews views) =>
        views.Schema != DesignViews.CurrentSchema || ViewKinds.All.Any(v => !IsCurrent(views[v]));

    /// <summary>The views in schema 2. Views that are already come back as they were (the same instance).</summary>
    public static DesignViews Migrate(DesignViews views)
    {
        if (!Needs(views)) return views;
        var result = views with { Schema = DesignViews.CurrentSchema };
        string? mobileVersion = null;
        foreach (var view in ViewKinds.All)
        {
            var design = views[view];
            if (IsCurrent(design)) continue;
            ViewDesign migrated;
            if (design.LinkedTo is { } linked)
                migrated = design with { Mode = ViewMode.Linked, Base = linked, InheritsFrom = linked, BaseVersion = null };
            else if (design.Mode == ViewMode.Own)
                migrated = design with
                {
                    InheritsFrom = null,
                    BaseVersion = design.Base is { } @base && @base != view ? design.BaseVersion ?? TryVersionOf(views, @base) : null,
                    Base = design.Base == view ? null : design.Base
                };
            else if (view == ViewKind.Mobile)
                migrated = design with { Mode = ViewMode.Own, Base = null, BaseVersion = null, InheritsFrom = null };
            else
                migrated = design with
                {
                    Mode = ViewMode.Own,
                    Base = ViewKind.Mobile,
                    BaseVersion = mobileVersion ??= TryVersionOf(views, ViewKind.Mobile),
                    InheritsFrom = null
                };
            result = result.With(view, migrated);
        }
        return result;
    }

    /// <summary>A view in schema 2: its mode set, and the schema-1 field and the base version in step with it.</summary>
    private static bool IsCurrent(ViewDesign design) => design.Mode switch
    {
        ViewMode.Linked => design.Base is { } b && design.InheritsFrom == b && design.BaseVersion is null,
        ViewMode.Own => design.InheritsFrom is null && (design.Base is null ? design.BaseVersion is null : design.BaseVersion is not null),
        _ => false
    };

    private static string? TryVersionOf(DesignViews views, ViewKind view)
    {
        try { return VersionOf(views.Resolve(view)); }
        catch (DomainException) { return null; } // links that loop: DesignViews.Checked refuses them
    }

    /// <summary>The version of what <paramref name="view"/> shows now (<see cref="VersionOf(ViewDesign)"/>).</summary>
    public static string VersionOf(DesignViews views, ViewKind view) => VersionOf(views.Resolve(view));

    /// <summary>
    /// A stable content hash of a view's regions and placements (the first <see cref="VersionLength"/> lowercase hex
    /// digits of a SHA-256): the same arrangement always gives the same version, whatever the order of its style tokens or
    /// the properties of a block's data, and whatever the view's mode or base.
    /// </summary>
    public static string VersionOf(ViewDesign design)
    {
        var node = JsonSerializer.SerializeToNode(new { regions = design.AllRegions, placements = design.AllPlacements }, Json);
        var text = Canonical(node)?.ToJsonString() ?? "{}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexStringLower(hash)[..VersionLength];
    }

    /// <summary>The node with object properties sorted, and nulls, empty objects and empty arrays left out.</summary>
    private static JsonNode? Canonical(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                var sorted = new JsonObject();
                foreach (var (key, value) in o.OrderBy(p => p.Key, StringComparer.Ordinal))
                    if (Canonical(value) is { } v && !IsEmpty(v)) sorted[key] = v;
                return sorted;
            case JsonArray a:
                var items = new JsonArray();
                foreach (var item in a) items.Add(Canonical(item));
                return items;
            case null:
                return null;
            default:
                return node.DeepClone();
        }
    }

    private static bool IsEmpty(JsonNode node) => node is JsonObject { Count: 0 } or JsonArray { Count: 0 };
}
