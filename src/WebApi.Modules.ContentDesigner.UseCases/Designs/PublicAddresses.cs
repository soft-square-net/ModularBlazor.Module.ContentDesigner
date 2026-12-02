using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

/// <summary>A page's own address and its AMP page's, as they go into the pages and the JSON-LD.</summary>
public sealed record PageAddresses(string? Canonical, string Amp);

/// <summary>
/// Where a post's pages are public. With <see cref="ContentDesignerOptions.SiteBaseUrl"/> set and a site path
/// (<c>/{prefix}/{slug}</c>), they are the site's: the canonical page at that path, the AMP page at
/// <c>/amp/{publicId}/{slug}</c>. Without either, the canonical link is Content's permalink (after the site's address, if
/// any) and the AMP page is <see cref="ContentDesignerOptions.AmpUrlTemplate"/>.
/// <para><c>{tenant}</c> in a setting is always the id of the tenant the server resolved for the request, escaped; nothing
/// the caller sends is put there.</para>
/// </summary>
public static class PublicAddresses
{
    private const string TenantPlaceholder = "{tenant}";
    private const string SlugPlaceholder = "{slug}";
    private const string SiteAmpPath = "/amp/{publicId}/{slug}";

    /// <summary>A setting with <c>{tenant}</c> filled in. A template that needs a tenant fails without one.</summary>
    public static string ForTenant(string template, ITenantContext tenant) =>
        template.Contains(TenantPlaceholder, StringComparison.Ordinal)
            ? template.Replace(TenantPlaceholder, Uri.EscapeDataString(tenant.Required.Id), StringComparison.Ordinal)
            : template;

    /// <summary>A permalink or path after the site's address; an absolute http(s) address stays as it is.</summary>
    public static string? Absolute(string siteBaseUrl, string? permalink) =>
        permalink is null ? null
        : IsWeb(permalink) ? permalink // on Unix "/x" is an absolute file URI
        : siteBaseUrl.TrimEnd('/') + "/" + permalink.TrimStart('/');

    public static bool IsWeb(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";

    /// <param name="siteBaseUrl">The site's address, <c>{tenant}</c> already filled in.</param>
    /// <param name="ampTemplate">The AMP setting, <c>{tenant}</c> already filled in.</param>
    /// <param name="publicId">The post's public id.</param>
    /// <param name="permalink">Content's permalink of the post.</param>
    /// <param name="sitePath">The post's path on the site in the page's culture, or null when it has none.</param>
    public static PageAddresses Of(string siteBaseUrl, string ampTemplate, string publicId, string? permalink, string? sitePath)
    {
        var path = IsSitePath(sitePath) ? sitePath : null;
        var slug = path?[(path.LastIndexOf('/') + 1)..];
        var onSite = siteBaseUrl.Length > 0 && path is not null;
        var isDefault = string.IsNullOrWhiteSpace(ampTemplate) || ampTemplate == ContentDesignerOptions.DefaultAmpUrlTemplate;

        var amp = onSite && isDefault ? siteBaseUrl.TrimEnd('/') + SiteAmpPath
            // A template that needs a slug the post does not have would make a broken address: the render route instead.
            : isDefault || (slug is null && ampTemplate.Contains(SlugPlaceholder, StringComparison.Ordinal)) ? ContentDesignerOptions.DefaultAmpUrlTemplate
            : ampTemplate;
        amp = amp.Replace("{publicId}", Uri.EscapeDataString(publicId), StringComparison.Ordinal)
            .Replace(SlugPlaceholder, slug ?? "", StringComparison.Ordinal); // as it is in the canonical link

        return new PageAddresses(Absolute(siteBaseUrl, onSite ? path : permalink), amp);
    }

    /// <summary>
    /// The path a working post will have once Content publishes it as it is. Content says it (<see cref="ContentPost.PlannedPaths"/>,
    /// by the kind's URL pattern): the culture's or its parents', else the one of every language. From a Content without URL
    /// patterns, by its old rule: the kind's URL prefix now and the slug of the culture or its parents, else of the first
    /// culture (ordinal), else the public id. Without a prefix now, the live version's path (null: none yet).
    /// </summary>
    public static string? SitePathOf(ContentPost post, string? culture)
    {
        if (post.PlannedPaths is { Count: > 0 } planned)
        {
            for (var c = culture; !string.IsNullOrEmpty(c); c = c.LastIndexOf('-') is var cut and > 0 ? c[..cut] : null)
                if (planned.FirstOrDefault(p => string.Equals(p.Key, c, StringComparison.OrdinalIgnoreCase)) is { Value.Length: > 0 } own)
                    return own.Value;
            if (planned.TryGetValue("und", out var shared)) return shared;
            return planned.OrderBy(p => p.Key, StringComparer.Ordinal).First().Value;
        }
        if (post.UrlPrefix is not { Length: > 0 } prefix) return post.CanonicalPath;
        var slugs = (post.Slugs ?? new Dictionary<string, string>()).OrderBy(s => s.Key, StringComparer.Ordinal).ToList();
        for (var c = culture; !string.IsNullOrEmpty(c); c = c.LastIndexOf('-') is var dash and > 0 ? c[..dash] : null)
            if (slugs.FirstOrDefault(s => string.Equals(s.Key, c, StringComparison.OrdinalIgnoreCase)) is { Value.Length: > 0 } match)
                return $"/{prefix}/{match.Value}";
        return $"/{prefix}/{(slugs.Count > 0 ? slugs[0].Value : post.PublicId)}";
    }

    /// <summary>A path from the site's root, with nothing that would point somewhere else.</summary>
    private static bool IsSitePath(string? path) =>
        path is { Length: > 1 } && path[0] == '/' && path[1] != '/' && path[^1] != '/' &&
        !path.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '?' or '#' or '\\');
}
