using System.Net.Http.Json;
using System.Text.Json;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Http;

/// <summary>
/// <see cref="IContentApi"/> over Content's HTTP API (<c>/api/content</c>). The wire types hold only the fields this
/// module reads, so Content can grow its responses freely; no package of Content is referenced.
/// </summary>
public sealed class ContentApi(Gateway gateway) : IContentApi
{
    private const string Service = "Content";

    private sealed record PostContentWire(Guid ContentId, int Order, bool Required, int? PinnedRevision, string NodeId, string FieldKey,
        int FieldVersion, string Stage, int Revision, int? AcceptedRevision, string? SectionId = null, string? AssigneeId = null,
        string? ReviewNote = null, bool Drift = false, Guid? UnitId = null, LockWire? Lock = null, string? RichText = null);

    private sealed record LockWire(string HolderId, DateTimeOffset ExpiresAt, bool Mine);

    private sealed record LockStateWire(bool Applies, LockWire? Lock);

    private sealed record PostWire(int Id, string Title, int Version, string PublicId, string? Permalink, string SchemaId, int SchemaVersion,
        JsonElement Document, List<PostContentWire>? Contents, string? PostKind = null, string? PressId = null, string? CategoryId = null,
        List<string>? Categories = null, Guid? UnitId = null, string? UnitPath = null, string? UrlPrefix = null, string? CanonicalPath = null,
        Dictionary<string, string>? Slugs = null, List<TranslationWire>? Translations = null, Dictionary<string, string>? PlannedPaths = null,
        string? OwnerId = null, bool OwnerMayEdit = false);

    private sealed record TranslationWire(string? Language, Dictionary<string, Dictionary<string, OverlayText>>? Nodes = null);

    private sealed record PublishedWire(int Id, string PublicId, string? Permalink, string Title, DateTimeOffset PublishedAt,
        string SchemaId, int SchemaVersion, JsonElement Document, List<string>? ServedLanguages, string? PostKind = null,
        string? CanonicalPath = null, string? OriginalLanguage = null, List<string>? Languages = null, List<AddressWire>? Addresses = null);

    private sealed record AddressWire(string? Culture, string? Path);

    private sealed record FeedEventWire(long Id, string Type, int? PostId, Guid? ContentId, int Version, int? Revision, string? Stage, string By, DateTimeOffset At,
        string? Detail = null);

    private sealed record ContentSummaryWire(Guid Id, string NodeId, string FieldKey, int FieldVersion, string? SectionId, string? AssigneeId,
        string Stage, int Revision, int? AcceptedRevision, DateTimeOffset UpdatedAt, bool Archived, Guid? UnitId = null);

    private sealed record ContentDetailWire(Guid Id, string NodeId, string FieldKey, int FieldVersion, JsonElement Values, string? SectionId,
        string? AssigneeId, string Stage, int Revision, int? AcceptedRevision, DateTimeOffset UpdatedAt, DateTimeOffset? ArchivedAt,
        Guid? UnitId = null, int Version = 0);

    private sealed record CategoryWire(string Id, string? Name, string? NameEn, string? NameAr);

    private sealed record FeedPageWire(List<FeedEventWire>? Events, long Last, bool More);

    public async Task<ContentPost?> GetPostAsync(int postId, CancellationToken ct)
    {
        var post = await Gateway.ReadAsync<PostWire>(Service, await gateway.SendAsync(Service, HttpMethod.Get, $"/api/content/posts/{postId}", null, ct), ct);
        if (post is null) return null;
        var schema = DocumentSchema(post.Document, post.SchemaId, post.SchemaVersion);
        return new ContentPost(post.Id, post.PublicId, post.Permalink, post.Title, Kind(post.PostKind, schema.Id), schema.Version, post.Version, post.Document,
            [.. (post.Contents ?? []).OrderBy(c => c.Order).Select(c => new PostContentInfo(c.ContentId.ToString(), c.NodeId, c.FieldKey,
                c.FieldVersion, c.Order, c.Required, c.Revision, c.AcceptedRevision, c.PinnedRevision, c.Stage, c.SectionId, c.AssigneeId,
                c.ReviewNote, c.Drift, c.UnitId, Lock(c.Lock)) { RichText = c.RichText })],
            post.PressId, Categories(post.CategoryId, post.Categories), post.UnitId, post.UnitPath, post.UrlPrefix, schema.Id, post.CanonicalPath,
            post.Slugs, [.. (post.Translations ?? []).Select(t => t.Language).OfType<string>()])
        {
            PlannedPaths = post.PlannedPaths is { Count: > 0 } planned ? planned : null,
            OwnerId = post.OwnerId,
            OwnerMayEdit = post.OwnerMayEdit,
            Overlays = [.. (post.Translations ?? []).Where(t => t is { Language.Length: > 0, Nodes.Count: > 0 }).Select(t => new PostOverlay(t.Language!,
                t.Nodes!.ToDictionary(n => n.Key, n => (IReadOnlyDictionary<string, OverlayText>)n.Value, StringComparer.Ordinal)))]
        };
    }

    public async Task<PublishedPost?> GetPublishedAsync(string publicId, string? culture, CancellationToken ct)
    {
        var path = $"/api/content/public/{Uri.EscapeDataString(publicId)}" + (culture is { Length: > 0 } ? $"?culture={Uri.EscapeDataString(culture)}" : "");
        var post = await Gateway.ReadAsync<PublishedWire>(Service, await gateway.SendAsync(Service, HttpMethod.Get, path, null, ct), ct);
        if (post is null) return null;
        var schema = DocumentSchema(post.Document, post.SchemaId, post.SchemaVersion);
        return new PublishedPost(post.Id, post.PublicId, post.Permalink, post.Title, post.PublishedAt, Kind(post.PostKind, schema.Id), schema.Version, post.Document,
            post.ServedLanguages ?? [], schema.Id, post.CanonicalPath)
        {
            OriginalLanguage = post.OriginalLanguage is { Length: > 0 } original ? original : null,
            Languages = post.Languages ?? [],
            Addresses = [.. (post.Addresses ?? []).Where(a => a.Culture is { Length: > 0 } && a.Path is { Length: > 0 }).Select(a => (a.Culture!, a.Path!))]
        };
    }

    private sealed record LookupItemWire(string? Key, string? Text, Dictionary<string, string?>? Extra);

    private sealed record ReferencedListWire(List<ReferencedItemWire>? Items);

    private sealed record ReferencedItemWire(string? PublicId, string? Title, string? Summary, string? Path, ListImageWire? LeadImage,
        string? PostKind = null);

    private sealed record ListImageWire(string? Url, int Width, int Height);

    public async Task<IReadOnlyDictionary<string, ReferencedPost>> ReferencedPostsAsync(IReadOnlyCollection<string> ids, string language, CancellationToken ct)
    {
        var result = new Dictionary<string, ReferencedPost>(StringComparer.Ordinal);
        var keys = ids.Where(id => id.Length > 0 && id.All(char.IsAsciiDigit)).Distinct(StringComparer.Ordinal).Take(IContentApi.MaxReferencedPosts).ToList();
        if (keys.Count == 0) return result;

        // The lookup answers a gone post too (its last headline, marked), so a stored reference never breaks. It needs a
        // signed-in caller: an anonymous page shows the headlines the values were picked with.
        using var response = await gateway.SendAsync(Service, HttpMethod.Get,
            "/api/content/lookups/posts/keys?keys=" + Uri.EscapeDataString(string.Join(',', keys)), null, ct);
        if (!response.IsSuccessStatusCode) return result;
        var items = await response.Content.ReadFromJsonAsync<List<LookupItemWire>>(Gateway.Json, ct) ?? [];
        foreach (var item in items)
        {
            if (item is not { Key.Length: > 0, Text.Length: > 0 }) continue;
            var live = item.Extra?.GetValueOrDefault("Live") is not { } flag || !string.Equals(flag, "false", StringComparison.OrdinalIgnoreCase);
            result[item.Key] = new ReferencedPost(item.Text, Live: live);
            if (!live || item.Extra?.GetValueOrDefault("PublicId") is not { Length: > 0 } publicId) continue;

            // The live post as the lists show it in this language: its headline, summary, lead image and address.
            var route = $"/api/content/public/lists/{Uri.EscapeDataString(language)}?pageSize=1&post={Uri.EscapeDataString(publicId)}";
            ReferencedListWire? list;
            try { list = await Gateway.ReadAsync<ReferencedListWire>(Service, await gateway.SendAsync(Service, HttpMethod.Get, route, null, ct), ct); }
            catch (ExternalApiException) { continue; } // its headline from the lookup, without an address
            if (list?.Items?.FirstOrDefault(i => i.PublicId == publicId) is { Path.Length: > 0 } listed)
                result[item.Key] = new ReferencedPost(listed.Title is { Length: > 0 } title ? title : item.Text, listed.Path, listed.Summary,
                    listed.LeadImage is { Url.Length: > 0, Width: > 0, Height: > 0 } image ? new ReferencedImage(image.Url, image.Width, image.Height) : null,
                    Kind: listed.PostKind is { Length: > 0 } kind ? kind : null);
        }
        return result;
    }

    private sealed record PublicListWire(List<PublicItemWire>? Items, bool Amp);

    private sealed record PublicItemWire(string? PublicId, string? Title, string? Summary, string? Path, string? Html);

    public async Task<PublicPosts?> ListPublishedAsync(PostListAsk ask, CancellationToken ct)
    {
        var route = "/api/content/public/lists/" + Uri.EscapeDataString(ask.Language) + ask.Source switch
        {
            "section" => "/terms/" + Uri.EscapeDataString(ask.Key ?? ""),
            "tag" => "/concepts/" + Uri.EscapeDataString(ask.Key ?? ""),
            _ => ""
        };
        var query = new List<string> { $"pageSize={ask.Count}", "display=" + Uri.EscapeDataString(ask.Display), $"heading={ask.HeadingLevel}" };
        if (ask.Device is { } device) query.Add("device=" + Uri.EscapeDataString(device));
        if (ask.Source == "post") query.Add("post=" + Uri.EscapeDataString(ask.Key ?? ""));
        var list = await Gateway.ReadAsync<PublicListWire>(Service,
            await gateway.SendAsync(Service, HttpMethod.Get, route + "?" + string.Join('&', query), null, ct), ct);
        if (list is null) return null;
        var items = (list.Items ?? []).Where(i => i is { PublicId: not null, Path: not null })
            // A Content without ?post= answers the latest posts: only the post asked for is shown.
            .Where(i => ask.Source != "post" || i.PublicId == ask.Key)
            .Select(i => new PublicPost(i.PublicId!, i.Title ?? "", i.Summary, i.Path!, i.Html));
        return new PublicPosts([.. items], list.Amp);
    }

    public Task<string?> RenderPublishedAsync(string publicId, string display, bool amp, string? culture, CancellationToken ct) =>
        RenderAsync($"/api/content/public/{Uri.EscapeDataString(publicId)}/render", display, amp, culture, ct);

    public Task<string?> RenderPostAsync(int postId, string display, bool amp, string? culture, CancellationToken ct) =>
        RenderAsync($"/api/content/posts/{postId}/render", display, amp, culture, ct);

    private async Task<string?> RenderAsync(string route, string display, bool amp, string? culture, CancellationToken ct)
    {
        var path = route + $"?display={Uri.EscapeDataString(display)}"
            + (amp ? "&device=amp" : "") + (culture is { Length: > 0 } ? $"&culture={Uri.EscapeDataString(culture)}" : "");
        using var response = await gateway.SendAsync(Service, HttpMethod.Get, path, null, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        if (!response.IsSuccessStatusCode) throw await Gateway.FailureAsync(Service, response, ct);
        return await response.Content.ReadAsStringAsync(ct);
    }

    public async Task<FeedPage> GetPostEventsAsync(int postId, long after, CancellationToken ct)
    {
        var page = await Gateway.ReadAsync<FeedPageWire>(Service,
            await gateway.SendAsync(Service, HttpMethod.Get, $"/api/content/posts/{postId}/events?after={after}", null, ct), ct);
        return page is null
            ? new FeedPage([], after, false)
            : new FeedPage([.. (page.Events ?? []).Select(e => new FeedEvent(e.Id, e.Type, e.PostId, e.ContentId?.ToString(), e.Version, e.Revision, e.Stage, e.By, e.At, e.Detail))],
                page.Last, page.More);
    }

    public async Task<IReadOnlyList<LibraryContent>> ListContentsAsync(LibraryFilter filter, CancellationToken ct)
    {
        var query = new List<string> { $"skip={Math.Max(0, filter.Skip)}", $"take={Math.Clamp(filter.Take, 1, 200)}" };
        if (filter.FieldKey is { Length: > 0 } field) query.Add("fieldKey=" + Uri.EscapeDataString(field));
        if (filter.Stage is { Length: > 0 } stage) query.Add("stage=" + Uri.EscapeDataString(stage));
        if (filter.SectionId is { Length: > 0 } section) query.Add("sectionId=" + Uri.EscapeDataString(section));
        if (filter.UnitId is { } unit) query.Add($"unitId={unit}");
        var items = await Gateway.ReadAsync<List<ContentSummaryWire>>(Service,
            await gateway.SendAsync(Service, HttpMethod.Get, "/api/content/contents?" + string.Join('&', query), null, ct), ct);
        return [.. (items ?? []).Select(c => new LibraryContent(c.Id.ToString(), c.NodeId, c.FieldKey, c.FieldVersion, c.Stage, c.Revision,
            c.AcceptedRevision, c.SectionId, c.AssigneeId, c.UpdatedAt, c.Archived, c.UnitId))];
    }

    public async Task<IReadOnlyList<CategoryName>> ListCategoriesAsync(string? pressId, CancellationToken ct)
    {
        var path = "/api/content/categories" + (pressId is { Length: > 0 } ? "?pressId=" + Uri.EscapeDataString(pressId) : "");
        var items = await Gateway.ReadAsync<List<CategoryWire>>(Service, await gateway.SendAsync(Service, HttpMethod.Get, path, null, ct), ct);
        return [.. (items ?? []).Select(c => new CategoryName(c.Id, c.NameEn ?? c.Name ?? c.Id, c.NameAr ?? c.Name ?? c.Id))];
    }

    public async Task<LibraryContentDetail?> GetContentAsync(string contentId, CancellationToken ct)
    {
        if (!Guid.TryParse(contentId, out var id)) return null;
        var c = await Gateway.ReadAsync<ContentDetailWire>(Service, await gateway.SendAsync(Service, HttpMethod.Get, $"/api/content/contents/{id}", null, ct), ct);
        return c is null ? null : new LibraryContentDetail(new LibraryContent(c.Id.ToString(), c.NodeId, c.FieldKey, c.FieldVersion, c.Stage,
            c.Revision, c.AcceptedRevision, c.SectionId, c.AssigneeId, c.UpdatedAt, c.ArchivedAt is not null, c.UnitId), c.Values, c.Version);
    }

    public async Task AttachContentAsync(int postId, int postVersion, string contentId, int? index, bool required, CancellationToken ct)
    {
        if (!Guid.TryParse(contentId, out var id)) throw new ExternalApiException(Service, 404, $"'{contentId}' is not a content id.");
        using var response = await gateway.SendAsync(Service, HttpMethod.Post, $"/api/content/posts/{postId}/contents",
            new { version = postVersion, contentId = id, index, required }, ct);
        if (!response.IsSuccessStatusCode) throw await Gateway.FailureAsync(Service, response, ct);
    }

    public async Task DetachContentAsync(int postId, int postVersion, string contentId, CancellationToken ct)
    {
        if (!Guid.TryParse(contentId, out var id)) throw new ExternalApiException(Service, 404, $"'{contentId}' is not a content id.");
        using var response = await gateway.SendAsync(Service, HttpMethod.Delete, $"/api/content/posts/{postId}/contents/{id}?version={postVersion}", null, ct);
        if (!response.IsSuccessStatusCode) throw await Gateway.FailureAsync(Service, response, ct);
    }

    public async Task EditContentAsync(string contentId, int version, JsonElement values, CancellationToken ct)
    {
        if (!Guid.TryParse(contentId, out var id)) throw new ExternalApiException(Service, 404, $"'{contentId}' is not a content id.");
        using var response = await gateway.SendAsync(Service, HttpMethod.Put, $"/api/content/contents/{id}", new { version, values }, ct);
        if (!response.IsSuccessStatusCode) throw await Gateway.FailureAsync(Service, response, ct);
    }

    public async Task<ContentLockAnswer> LockContentAsync(string contentId, int postId, bool refresh, CancellationToken ct)
    {
        if (!Guid.TryParse(contentId, out var id)) throw new ExternalApiException(Service, 404, $"'{contentId}' is not a content id.");
        using var response = await gateway.SendAsync(Service, HttpMethod.Post,
            $"/api/content/contents/{id}/lock{(refresh ? "/refresh" : "")}", refresh ? null : new { postId }, ct);
        // A Content older than locks has no such route; whether the caller sees the content is checked again by the edit.
        if (response.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.MethodNotAllowed)
            return new ContentLockAnswer(false, null);
        if (!response.IsSuccessStatusCode) throw await Gateway.FailureAsync(Service, response, ct);
        var state = await response.Content.ReadFromJsonAsync<LockStateWire>(JsonSerializerOptions.Web, ct);
        return new ContentLockAnswer(state?.Applies ?? false, Lock(state?.Lock));
    }

    private static ContentLockInfo? Lock(LockWire? wire) => wire is null ? null : new ContentLockInfo(wire.HolderId, wire.ExpiresAt, wire.Mine);

    public async Task SetPostRootAsync(int postId, int version, int fieldVersion, JsonElement content, JsonElement style, CancellationToken ct)
    {
        using var response = await gateway.SendAsync(Service, HttpMethod.Put, $"/api/content/posts/{postId}/root",
            new { version, fieldVersion, content, style }, ct);
        if (!response.IsSuccessStatusCode) throw await Gateway.FailureAsync(Service, response, ct);
    }

    public async Task SetPostTranslationAsync(int postId, int version, string language,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, OverlayText>> nodes, CancellationToken ct)
    {
        var path = $"/api/content/posts/{postId}/translations/{Uri.EscapeDataString(language)}";
        using var response = nodes.Count == 0
            ? await gateway.SendAsync(Service, HttpMethod.Delete, $"{path}?version={version}", null, ct)
            : await gateway.SendAsync(Service, HttpMethod.Put, path, new { version, nodes }, ct);
        if (!response.IsSuccessStatusCode) throw await Gateway.FailureAsync(Service, response, ct);
    }

    /// <summary>The post's kind: Content's <c>postKind</c> (a root post field key), else the document's schema id.</summary>
    private static string Kind(string? postKind, string documentSchemaId) =>
        PostKindKeys.Normalize(string.IsNullOrWhiteSpace(postKind) ? documentSchemaId : postKind);

    /// <summary>The post's categories, the primary one first.</summary>
    private static List<string> Categories(string? primary, List<string>? all) =>
        [.. (string.IsNullOrEmpty(primary) ? [] : new[] { primary }).Concat(all ?? []).Distinct(StringComparer.Ordinal)];

    /// <summary>The document's root field and version (the post's own schema id when the document has none).</summary>
    private static (string Id, int Version) DocumentSchema(JsonElement document, string schemaId, int schemaVersion) =>
        document.ValueKind == JsonValueKind.Object && document.TryGetProperty("schemaId", out var id) && id.GetString() is { Length: > 0 } key
            ? (key, document.TryGetProperty("schemaVersion", out var v) && v.TryGetInt32(out var n) ? n : schemaVersion)
            : (schemaId, schemaVersion);
}
