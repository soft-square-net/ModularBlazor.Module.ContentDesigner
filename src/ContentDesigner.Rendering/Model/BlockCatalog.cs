using System.Text.Json;

namespace soft.square.net.ContentDesigner.Rendering.Model;

/// <summary>One link of a <c>related-links</c> block: a post, by title and address.</summary>
public sealed record RelatedLink(string Title, string Url, string? PublicId = null, string? PostId = null, string? Culture = null);

/// <summary>
/// The blocks a design holds itself (<c>block:{id}</c> parts), by template: what a template's data is, and the check of it.
/// The studio checks the data when a part is inserted (a refusal says why); the renderers read it again through
/// <see cref="Links"/>, which keeps only what is safe to write, so a saved design never writes a script address.
/// </summary>
public static class BlockCatalog
{
    /// <summary>The template of related posts: <c>{ "items": [ { title, permalink, publicId?, postId?, culture? } ] }</c>.</summary>
    public const string RelatedLinks = "related-links";

    /// <summary>The template of an ad slot: a marker the site turns into an ad (<see cref="Model.AdSlot"/>).</summary>
    public const string AdSlot = "ad-slot";

    /// <summary>The template of a widget area: a marker the site fills with the tenant's widgets (<see cref="Model.WidgetArea"/>).</summary>
    public const string WidgetArea = "widget-area";

    /// <summary>The ids of the registered templates (the built-in ones, and the ones a client module added).</summary>
    public static IReadOnlyList<string> Templates => [.. BlockRegistry.Templates.Select(t => t.Id)];

    public const int MaxLinks = 8;
    public const int MaxTitle = 300;
    public const int MaxUrl = 2000;
    public const int MaxDataBytes = 16 * 1024;

    public static bool IsTemplate(string? template) => BlockRegistry.Find(template) is not null;

    /// <summary>A registered template, or null.</summary>
    public static BlockPartTemplate? Find(string? template) => BlockRegistry.Find(template);

    /// <summary>The permission an edit of a block of this template needs (null: none, or a template the catalog does not know).</summary>
    public static string? RequiredPermission(string? template) => BlockRegistry.Find(template)?.RequiredPermission;

    /// <summary>The data a new block of the template starts with (checked, as an insert would), or null when the template has none or is unknown.</summary>
    public static JsonElement? Starter(string? template)
    {
        if (Find(template) is not { Starter: { Length: > 0 } text }) return null;
        using var document = JsonDocument.Parse(text);
        return Check(template, document.RootElement.Clone(), out _);
    }

    /// <summary>Adds a template to the catalog (a client module's block), or replaces the one with its id.</summary>
    public static void Register(BlockPartTemplate template) => BlockRegistry.Register(template);

    /// <summary>
    /// The data of a template, checked and cut down to the fields the template knows; null with a <paramref name="reason"/> when it does not fit.
    /// </summary>
    public static JsonElement? Check(string? template, JsonElement data, out string reason)
    {
        reason = "";
        if (!IsTemplate(template)) { reason = $"The studio has no block template '{template}' (it has: {string.Join(", ", Templates)})."; return null; }
        if (data.ValueKind != JsonValueKind.Object) { reason = "The data of a block is a JSON object."; return null; }
        if (data.GetRawText().Length > MaxDataBytes) { reason = $"The data of a block is at most {MaxDataBytes} characters."; return null; }
        var (kept, why) = BlockRegistry.Find(template)!.Check(data);
        reason = why;
        return kept;
    }

    internal static (JsonElement? Data, string Reason) CheckLinksData(JsonElement data)
    {
        var kept = CheckLinks(data, out var reason);
        return (kept, reason);
    }

    private static JsonElement? CheckLinks(JsonElement data, out string reason)
    {
        reason = "";
        if (!data.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
        { reason = "Related links need an 'items' list."; return null; }
        if (items.GetArrayLength() is 0 or > MaxLinks)
        { reason = $"Related links hold 1 to {MaxLinks} links."; return null; }

        var result = new List<Dictionary<string, string>>();
        foreach (var item in items.EnumerateArray())
        {
            var link = Link(item);
            if (link is null) { reason = "Each related link needs a title and a permalink (a path from the site, or an http/https address)."; return null; }
            var entry = new Dictionary<string, string> { ["title"] = link.Title, ["permalink"] = link.Url };
            if (link.PublicId is not null) entry["publicId"] = link.PublicId;
            if (link.PostId is not null) entry["postId"] = link.PostId;
            if (link.Culture is not null) entry["culture"] = link.Culture;
            result.Add(entry);
        }
        return JsonSerializer.SerializeToElement(new { items = result });
    }

    /// <summary>The links a <c>related-links</c> block's data holds; the ones that do not pass the check are left out.</summary>
    public static IReadOnlyList<RelatedLink> Links(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) return [];
        return [.. items.EnumerateArray().Select(Link).OfType<RelatedLink>().Take(MaxLinks)];
    }

    private static RelatedLink? Link(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) return null;
        var title = Text(item, "title", MaxTitle);
        var url = Text(item, "permalink", MaxUrl);
        if (string.IsNullOrWhiteSpace(title) || url is null || !IsSafeUrl(url)) return null;
        return new RelatedLink(title.Trim(), url, Text(item, "publicId", 64), Text(item, "postId", 64), Text(item, "culture", 35));
    }

    /// <summary>A string property up to <paramref name="max"/> characters; a number is read as its text (post ids); null otherwise.</summary>
    private static string? Text(JsonElement item, string name, int max)
    {
        if (!item.TryGetProperty(name, out var value)) return null;
        var text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };
        return text is { Length: > 0 } && text.Length <= max && !text.Any(char.IsControl) ? text : null;
    }

    /// <summary>A path of the site ("/news/x"; not "//host") or an http or https address: never a script or data address.</summary>
    public static bool IsSafeUrl(string url) =>
        url.Length <= MaxUrl
        && (url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal) && !url.Contains('\\')
            || Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https");

    /// <summary>The words the block writes itself, in the page's language: Arabic, else English.</summary>
    public static string Heading(string culture) =>
        culture.Split('-')[0].Equals("ar", StringComparison.OrdinalIgnoreCase) ? "مواضيع ذات صلة" : "Related posts";
}
