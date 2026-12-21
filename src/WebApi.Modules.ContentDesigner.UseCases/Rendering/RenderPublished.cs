using soft.square.net.WebApi.Modules.ContentDesigner.Core;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using soft.square.net.ContentDesigner.Rendering;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate.Specifications;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Rendering;

/// <summary>
/// A public page: its HTML, and the distinct web pages the post's design publishes (<see cref="DesignOutputs"/>):
/// <c>[responsive]</c>, or the web views whose page differs, base first (<c>[mobile, desktop]</c>). The render route sends
/// them as <c>X-Design-Outputs</c>, so a caller knows whether it needs to ask per device.
/// </summary>
public sealed record RenderedHtml(string Html, IReadOnlyList<string> Outputs)
{
    public RenderedHtml(string html) : this(html, [DesignOutputs.Responsive]) { }
}

/// <summary>
/// The published design of a published post, as the canonical page or the AMP page, in a culture (the post's source
/// language when none is asked). Anonymous: the post comes from Content's public API. Cached per tenant, post,
/// publication of the design, culture, and what Content serves now: its publishedAt, and a hash of the title, addresses
/// and document, so a new slug or translation shows at once. A page with post list blocks reads their lists first and
/// they (display, view and each item) are part of the key: a new, changed or taken down post shows at once.
/// <para><see cref="View"/> (<c>mobile</c>, <c>tablet</c> or <c>desktop</c>; independent views V2) asks for the page that web
/// view is served (<see cref="soft.square.net.ContentDesigner.Rendering.PageRenderer.RenderViewAsync"/>); none: the
/// responsive page, or Mobile (the base) when the web views differ. It is part of the cache key. The AMP page ignores it.</para>
/// </summary>
public sealed record RenderPublishedQuery(string PublicId, bool Amp = false, string? Culture = null, string? View = null, bool WithoutAds = false) : IQuery<Result<RenderedHtml>>;

public sealed class RenderPublishedHandler(
    IReadRepository<PostDesign> designs,
    IContentApi content,
    DesignWorkbench workbench,
    IMemoryCache cache,
    ITenantContext tenant,
    IOptions<ContentDesignerOptions> options) : IQueryHandler<RenderPublishedQuery, Result<RenderedHtml>>
{
    public async ValueTask<Result<RenderedHtml>> Handle(RenderPublishedQuery query, CancellationToken ct) =>
        await DesignResults.Calling<RenderedHtml>(async () =>
        {
            if (query.View is { } asked && !DesignOutputs.IsWebView(asked))
                return Result<RenderedHtml>.Invalid(new ValidationError(nameof(query.View),
                    Texts.T("The view '{0}' is not one of mobile, tablet or desktop.", asked)));
            var view = query.Amp ? null : query.View?.ToLowerInvariant();
            if (await designs.FirstOrDefaultAsync(new DesignByPublicIdSpec(query.PublicId), ct) is not { Published: { } published } design)
                return Result<RenderedHtml>.NotFound(Texts.T("Post {0} has no published design.", query.PublicId));
            if (await content.GetPublishedAsync(query.PublicId, query.Culture, ct) is not { } post)
                return Result<RenderedHtml>.NotFound(Texts.T("Post {0} is not published.", query.PublicId));

            var culture = query.Culture ?? post.ServedLanguages.FirstOrDefault() ?? "en";
            // The posts of the page's post list blocks, read before the cache: what they show is part of the page.
            var lists = published.Views.Format is null
                ? await workbench.PostListsAsync(post.Document, DesignWorkbench.ByNode(published.NodeIds), post.PublicId, culture, query.Amp, ct)
                : null;
            // The tenant's setting: the page's blocks through the displays kept with the design. Its page is another one.
            var saved = published.Views.Format is null ? await workbench.SavedDisplaysAsync(design, ct) : null;
            // A design that was deleted and made anew counts its versions again: the publication time tells them apart.
            var key = string.Join('|', "contentdesigner-render", tenant.TenantId, query.PublicId, post.PublishedAt.UtcTicks,
                published.DesignVersion, published.PublishedAt.UtcTicks, culture, query.Amp ? "amp" : "web", view ?? "", query.WithoutAds ? "no-ads" : "", published.Views.Format ?? "", Fingerprint(post), Fingerprint(lists),
                Fingerprint(design.PublishedFields), saved is null ? "" : "displays");
            if (cache.TryGetValue(key, out RenderedHtml? hit) && hit is not null) return hit;

            // A design that names a format is the post rendered through that page display (Content renders displays);
            // its own arrangement is kept for when the format is cleared.
            RenderedHtml html;
            var whole = true;
            if (published.Views.Format is { } format)
            {
                if (await content.RenderPublishedAsync(query.PublicId, format, query.Amp, culture, ct) is not { } formatted)
                    return Result<RenderedHtml>.NotFound(Texts.T("Post {0} is not published.", query.PublicId));
                html = new RenderedHtml(formatted);
            }
            else
            {
                var readers = await workbench.ReadersAsync(design.PublishedFields, post.Document, ct);
                // The post's own values may hold what a rule hides, and they are the page: better none for now.
                if (readers.RootWithheld)
                    return Result<RenderedHtml>.Unavailable(Texts.T("The page cannot be shown now: the rules of its fields could not be read. Try again later."));
                whole = !readers.Withheld;
                var page = await workbench.RenderPublishedAsync(published, post, query.Amp, culture, ct, lists, view, query.WithoutAds, readers, saved);
                html = new RenderedHtml(page.Html, page.Outputs ?? await workbench.OutputsAsync(published.Views, ct));
            }
            // A page with values left out is not kept: it is whole again as soon as DynamicFields answers.
            if (whole && options.Value.RenderCacheMinutes > 0)
                cache.Set(key, html, new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(options.Value.RenderCacheMinutes),
                    Size = html.Html.Length
                });
            return html;
        });

    private static string Fingerprint(IReadOnlyDictionary<string, RenderPostList>? lists) =>
        lists is not { Count: > 0 }
            ? ""
            : Convert.ToHexString(SHA256.HashData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(lists)));

    /// <summary>The field versions whose rules the page is made with: a backfill adds them without a new publication.</summary>
    private static string Fingerprint(IReadOnlyList<JsonElement>? fields) =>
        fields is null ? "" : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', fields.Select(f => f.GetRawText())))));

    private static string Fingerprint(PublishedPost post) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        string.Join('\n', post.Title, post.Permalink, post.CanonicalPath,
            post.Document.ValueKind == JsonValueKind.Undefined ? "" : post.Document.GetRawText()))));
}
