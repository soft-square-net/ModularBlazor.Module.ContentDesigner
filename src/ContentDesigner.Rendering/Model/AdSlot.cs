using System.Text.Json;
using System.Text.RegularExpressions;

namespace soft.square.net.ContentDesigner.Rendering.Model;

/// <summary>What an <c>ad-slot</c> block's data says, read safely: the slot type's code, its kind, and where in the body it goes.</summary>
public sealed record AdSlotData(string Slot, string Kind, int? After, int? ReserveMobile, int? ReserveDesktop);

/// <summary>
/// The <c>ad-slot</c> template: a place in a view where the page shows an ad. The content designer owns only its shape and its
/// marker; which slot types exist, and whether a page shows an ad there, is the ads module's and the site's say
/// (the marker is the contract: <c>data-ad-slot</c>, <c>data-ad-kind</c>, <c>data-ad-place</c>, optional <c>data-ad-after</c>).
/// Data: <c>{ slot, kind, after?, reserve?: { mobile, desktop }, amp?: { size: [w, h] } }</c>; the checks never call the ads module.
/// </summary>
public static partial class AdSlot
{
    /// <summary>The permission an edit of an ad block needs. A name only: the ads module declares it.</summary>
    public const string RequiredPermission = "ads.place";

    public const string TopBanner = "top-banner";
    public const string InArticle = "in-article";
    public const string MobileAnchor = "mobile-anchor";
    public const string Rail = "rail";
    public const string Between = "between";

    public static IReadOnlyList<string> Kinds { get; } = [TopBanner, InArticle, MobileAnchor, Rail, Between];

    public const int MaxDataBytes = 2048;
    public const int MaxAfter = 50;
    public const int MaxReserve = 1000;
    public const int MaxAmpSize = 2000;

    private static readonly string[] Keys = ["slot", "kind", "after", "reserve", "amp"];

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,39}$")] private static partial Regex SlotPattern();
    [GeneratedRegex("^[A-Za-z0-9_-]{1,40}$")] private static partial Regex PlacePattern();
    [GeneratedRegex("^[a-z][a-z0-9]*(-[a-z0-9]+)*$")] private static partial Regex IdPattern();

    /// <summary>Whether <paramref name="id"/> is a slot type code (<c>^[a-z0-9][a-z0-9-]{0,39}$</c>).</summary>
    public static bool IsSlot(string? id) => id is not null && SlotPattern().IsMatch(id);

    /// <summary>Whether <paramref name="id"/> can be a marker id (<c>^[A-Za-z0-9_-]{1,40}$</c>, the pattern of <c>placed=</c>).</summary>
    public static bool IsPlace(string? id) => id is not null && PlacePattern().IsMatch(id);

    /// <summary>Whether <paramref name="id"/> can name a block template (lowercase words joined by '-').</summary>
    public static bool IsId(string? id) => id is { Length: <= 40 } && IdPattern().IsMatch(id);

    /// <summary>The data checked and cut down to its known keys; null with a reason when it does not fit.</summary>
    public static (JsonElement? Data, string Reason) Check(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object) return Fail("The data of an ad slot is a JSON object.");
        if (data.GetRawText().Length > MaxDataBytes) return Fail($"The data of an ad slot is at most {MaxDataBytes} characters.");
        foreach (var property in data.EnumerateObject())
            if (!Keys.Contains(property.Name)) return Fail($"An ad slot has no '{property.Name}' (it has: {string.Join(", ", Keys)}).");

        if (!data.TryGetProperty("slot", out var slot) || slot.ValueKind != JsonValueKind.String || !IsSlot(slot.GetString()))
            return Fail("An ad slot's 'slot' is the code of a slot type: lowercase letters, digits and '-', up to 40, starting with a letter or digit.");
        if (!data.TryGetProperty("kind", out var kind) || kind.ValueKind != JsonValueKind.String || !Kinds.Contains(kind.GetString()))
            return Fail($"An ad slot's 'kind' is one of: {string.Join(", ", Kinds)}.");

        var result = new Dictionary<string, object> { ["slot"] = slot.GetString()!, ["kind"] = kind.GetString()! };

        if (data.TryGetProperty("after", out var after) && after.ValueKind != JsonValueKind.Null)
        {
            if (kind.GetString() != InArticle) return Fail("Only an 'in-article' slot says 'after' (the paragraph it follows).");
            if (!InRange(after, 1, MaxAfter, out var paragraph)) return Fail($"'after' is a paragraph number from 1 to {MaxAfter}.");
            result["after"] = paragraph;
        }

        if (data.TryGetProperty("reserve", out var reserve) && reserve.ValueKind != JsonValueKind.Null)
        {
            if (reserve.ValueKind != JsonValueKind.Object) return Fail("'reserve' is { mobile, desktop } in pixels.");
            var sizes = new Dictionary<string, int>();
            foreach (var property in reserve.EnumerateObject())
            {
                if (property.Name is not ("mobile" or "desktop")) return Fail("'reserve' has 'mobile' and 'desktop' only.");
                if (!InRange(property.Value, 0, MaxReserve, out var pixels)) return Fail($"A 'reserve' is 0 to {MaxReserve} pixels.");
                sizes[property.Name] = pixels;
            }
            if (sizes.Count > 0) result["reserve"] = sizes;
        }

        if (data.TryGetProperty("amp", out var amp) && amp.ValueKind != JsonValueKind.Null)
        {
            if (amp.ValueKind != JsonValueKind.Object || amp.EnumerateObject().Any(p => p.Name != "size"))
                return Fail("'amp' is { size: [width, height] }.");
            if (amp.TryGetProperty("size", out var size))
            {
                if (size.ValueKind != JsonValueKind.Array || size.GetArrayLength() != 2
                    || !InRange(size[0], 1, MaxAmpSize, out var w) || !InRange(size[1], 1, MaxAmpSize, out var h))
                    return Fail($"An AMP size is [width, height], each 1 to {MaxAmpSize}.");
                result["amp"] = new { size = new[] { w, h } };
            }
        }
        return (JsonSerializer.SerializeToElement(result), "");
    }

    /// <summary>What the data says, or null when it does not pass <see cref="Check"/> (a renderer writes nothing for it).</summary>
    public static AdSlotData? Read(JsonElement data)
    {
        if (Check(data).Data is not { } kept) return null;
        int? Number(JsonElement from, string name) => from.TryGetProperty(name, out var value) && value.TryGetInt32(out var n) ? n : null;
        var reserve = kept.TryGetProperty("reserve", out var r) ? r : default;
        return new AdSlotData(kept.GetProperty("slot").GetString()!, kept.GetProperty("kind").GetString()!, Number(kept, "after"),
            reserve.ValueKind == JsonValueKind.Object ? Number(reserve, "mobile") : null,
            reserve.ValueKind == JsonValueKind.Object ? Number(reserve, "desktop") : null);
    }

    private static (JsonElement? Data, string Reason) Fail(string reason) => (null, reason);

    private static bool InRange(JsonElement value, int min, int max, out int number)
    {
        number = 0;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out number) && number >= min && number <= max;
    }
}
