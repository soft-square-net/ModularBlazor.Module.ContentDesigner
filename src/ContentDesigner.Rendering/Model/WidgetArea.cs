using System.Text.Json;

namespace soft.square.net.ContentDesigner.Rendering.Model;

/// <summary>
/// The <c>widget-area</c> template (Widgets W3): the place in a designed post where the tenant's widgets show (the sidebar, or the
/// related list after the body). The content designer owns only its shape and its marker
/// (<c>&lt;div class="mud-widget-area" data-widget-area="post.sidebar"&gt;&lt;/div&gt;</c>); which widgets stand in an area, and whether
/// a post hides them, is the Widgets module's and the site's say. Data: <c>{ "area": "post.sidebar" | "post.after-body" }</c>.
/// </summary>
public static class WidgetArea
{
    /// <summary>The permission an edit of a widget-area block needs. A name only: the Widgets module declares it.</summary>
    public const string RequiredPermission = "widgets.place";

    public const string Sidebar = "post.sidebar";
    public const string AfterBody = "post.after-body";

    /// <summary>The only areas a post has.</summary>
    public static IReadOnlyList<string> Areas { get; } = [Sidebar, AfterBody];

    public const int MaxDataBytes = 256;

    public static bool IsArea(string? area) => area is not null && Areas.Contains(area);

    /// <summary>The data checked and cut down to <c>area</c>; null with a reason when it does not fit.</summary>
    public static (JsonElement? Data, string Reason) Check(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object) return Fail("The data of a widget area is a JSON object.");
        if (data.GetRawText().Length > MaxDataBytes) return Fail($"The data of a widget area is at most {MaxDataBytes} characters.");
        foreach (var property in data.EnumerateObject())
            if (property.Name != "area") return Fail($"A widget area has no '{property.Name}' (it has: area).");
        if (!data.TryGetProperty("area", out var area) || area.ValueKind != JsonValueKind.String || !IsArea(area.GetString()))
            return Fail($"A widget area's 'area' is one of: {string.Join(", ", Areas)}.");
        return (JsonSerializer.SerializeToElement(new Dictionary<string, string> { ["area"] = area.GetString()! }), "");
    }

    /// <summary>The area the data names, or null when it does not pass <see cref="Check"/> (a renderer writes nothing for it).</summary>
    public static string? Read(JsonElement data) => Check(data).Data is { } kept ? kept.GetProperty("area").GetString() : null;

    private static (JsonElement? Data, string Reason) Fail(string reason) => (null, reason);
}
