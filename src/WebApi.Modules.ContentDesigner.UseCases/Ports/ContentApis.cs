using soft.square.net.WebApi.Modules.ContentDesigner.Core;
using System.Text.Json;
using System.Text.Json.Nodes;
using soft.square.net.ContentDesigner.Rendering.Model;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

/// <summary>A content attached to a post, as Content lists it (<c>PostContentDto</c>).</summary>
public sealed record PostContentInfo(
    string ContentId,
    string NodeId,
    string FieldKey,
    int FieldVersion,
    int Order,
    bool Required,
    int Revision,
    int? AcceptedRevision,
    int? PinnedRevision,
    string Stage,
    string? SectionId = null,
    string? AssigneeId = null,
    string? ReviewNote = null,
    bool Drift = false,
    Guid? UnitId = null,
    ContentLockInfo? Lock = null)
{
    /// <summary>What the caller may do to the content's rich text now (Content's <c>none</c>, <c>basic</c>, <c>full</c>); null: Content did not say.</summary>
    public string? RichText { get; init; }
}

/// <summary>
/// A lock of a content that a workflow run works on, as Content tells the caller: who holds it, until when without more
/// activity, and whether that is the caller (<see cref="Mine"/>).
/// </summary>
public sealed record ContentLockInfo(string HolderId, DateTimeOffset ExpiresAt, bool Mine);

/// <summary>
/// Content's answer to taking or refreshing a lock. <see cref="Applies"/> false: this content has no locks (no workflow run
/// works on it, the tenant's workflow commands are off, or this Content is older than locks).
/// </summary>
public sealed record ContentLockAnswer(bool Applies, ContentLockInfo? Lock);

/// <summary>
/// A post as the designer needs it (Content's <c>GET /posts/{id}</c>): its kind (a DynamicFields root post field key),
/// its working document (<c>{ schemaId, schemaVersion, content, style, children: [{ nodeId, schemaId, ... }] }</c>),
/// its contents, and how it is filed: its press, its categories (the primary one first), and the Organization unit the
/// workflow put it in, with the unit's path (null: no unit yet).
/// </summary>
public sealed record ContentPost(
    int Id,
    string PublicId,
    string? Permalink,
    string Title,
    string Kind,
    int KindVersion,
    int Version,
    JsonElement Document,
    IReadOnlyList<PostContentInfo> Contents,
    string? PressId = null,
    IReadOnlyList<string>? Categories = null,
    Guid? UnitId = null,
    string? UnitPath = null,
    string? UrlPrefix = null,
    string? DocumentSchemaId = null,
    string? CanonicalPath = null,
    IReadOnlyDictionary<string, string>? Slugs = null,
    IReadOnlyList<string>? Translations = null)
{
    /// <summary>
    /// The field whose version the document is written against: its root schema id. It is the kind itself, except for a
    /// legacy document (made from a title and a body), which has no DynamicFields field.
    /// </summary>
    public string DocumentField => DocumentSchemaId is { Length: > 0 } schema ? schema : Kind;

    /// <summary>Content's schema of a document made from a title and a body only: no values of the post's kind.</summary>
    public const string LegacyRoot = "legacy.basic";

    public bool HasLegacyRoot => DocumentField == LegacyRoot;

    /// <summary>
    /// The paths Content says a publication now would give the post (its <c>plannedPaths</c>, by its kind's URL pattern):
    /// culture → path, or <c>und</c> → the one path of every language (dated news: <c>/news/2026/12/02/{publicId}</c>).
    /// Null from a Content without URL patterns.
    /// </summary>
    public IReadOnlyDictionary<string, string>? PlannedPaths { get; init; }

    /// <summary>Who wrote the post, and whether they may still edit it now (a draft, a returned post, Content's edit window).</summary>
    public string? OwnerId { get; init; }
    public bool OwnerMayEdit { get; init; }

    /// <summary>The post's translations (<see cref="Translations"/> names their languages), see <c>PostLanguages</c>.</summary>
    public IReadOnlyList<PostOverlay> Overlays { get; init; } = [];
}

/// <summary>A post's text in one more language: per node id (<c>$root</c> for the post's own values), per value key.</summary>
public sealed record PostOverlay(string Language, IReadOnlyDictionary<string, IReadOnlyDictionary<string, OverlayText>> Nodes);

/// <summary>One translated value (a text, or a list of texts) and the hash of the original it was translated from.</summary>
public sealed record OverlayText(JsonElement Value, string SourceHash);

/// <summary>
/// A published post (Content's anonymous <c>GET /public/{publicId}?culture=</c>). <see cref="Permalink"/> is its address in
/// Content's API; <see cref="CanonicalPath"/> its path on the public site in the served culture, <c>/{prefix}/{slug}</c>
/// (null for a post that has no site address yet).
/// </summary>
public sealed record PublishedPost(
    int Id,
    string PublicId,
    string? Permalink,
    string Title,
    DateTimeOffset PublishedAt,
    string Kind,
    int KindVersion,
    JsonElement Document,
    IReadOnlyList<string> ServedLanguages,
    string? DocumentSchemaId = null,
    string? CanonicalPath = null)
{
    /// <inheritdoc cref="ContentPost.DocumentField"/>
    public string DocumentField => DocumentSchemaId is { Length: > 0 } schema ? schema : Kind;

    /// <summary>The language the post is written in (Content's <c>originalLanguage</c>); null from an older Content.</summary>
    public string? OriginalLanguage { get; init; }

    /// <summary>The languages of the post's live translations (Content's <c>languages</c>).</summary>
    public IReadOnlyList<string> Languages { get; init; } = [];

    /// <summary>The post's site path in each of its languages (Content's <c>addresses</c>), its own language first.</summary>
    public IReadOnlyList<(string Language, string Path)> Addresses { get; init; } = [];

    /// <summary>
    /// The language the served values are in, as Content's own render reads it: the served translation's, else the
    /// post's own language; else (an older Content) <paramref name="asked"/>.
    /// </summary>
    public string ValuesLanguage(string asked) => ServedLanguages.FirstOrDefault() ?? OriginalLanguage ?? asked;
}

/// <summary>One row of Content's change feed. <see cref="Detail"/> says more about some rows (a refused validation: its problems).</summary>
public sealed record FeedEvent(long Id, string Type, int? PostId, string? ContentId, int Version, int? Revision, string? Stage, string By, DateTimeOffset At,
    string? Detail = null);

public sealed record FeedPage(IReadOnlyList<FeedEvent> Events, long Last, bool More);

/// <summary>A content of Content's shared library (<c>ContentSummary</c>), as the studio's "add existing content" lists it.</summary>
public sealed record LibraryContent(
    string ContentId,
    string NodeId,
    string FieldKey,
    int FieldVersion,
    string Stage,
    int Revision,
    int? AcceptedRevision,
    string? SectionId,
    string? AssigneeId,
    DateTimeOffset UpdatedAt,
    bool Archived = false,
    Guid? UnitId = null);

/// <summary>One library content with its values: Content's <c>PostNode</c> (<c>{ nodeId, schemaId, schemaVersion, content, style, children }</c>).</summary>
/// <summary>One library content with its values (<see cref="Node"/>: Content's node) and its version, for an edit.</summary>
public sealed record LibraryContentDetail(LibraryContent Content, JsonElement Node, int Version = 0);

/// <summary>The library's filters (Content's <c>GET /contents</c>).</summary>
public sealed record LibraryFilter(string? FieldKey = null, string? Stage = null, string? SectionId = null, int Skip = 0, int Take = 20,
    Guid? UnitId = null);

/// <summary>A Content category with its names (Content's <c>GET /categories</c>).</summary>
public sealed record CategoryName(string Id, string NameEn, string NameAr);

/// <summary>
/// What a post list asks Content for: the language, the source (<c>latest</c>, <c>section</c>, <c>tag</c> or
/// <c>post</c>) with its term, concept or post id in <see cref="Key"/>, the list display, the device (null: the default
/// tree), how many posts and the heading level of their titles.
/// </summary>
public sealed record PostListAsk(string Language, string Source, string? Key, string Display, string? Device, int Count, int HeadingLevel);

/// <summary>A published post of a public list: <see cref="Path"/> is its address on the site.</summary>
public sealed record PublicPost(string PublicId, string Title, string? Summary, string Path, string? Html);

/// <summary>The posts of a public list; <see cref="Amp"/>: their HTML is AMP markup.</summary>
public sealed record PublicPosts(IReadOnlyList<PublicPost> Items, bool Amp = false);

/// <summary>
/// A post a Reference value names (DynamicFields' post references), as readers get it now: its headline, its address on
/// the site (null when it is not live, or not listed in the language asked), summary and lead image. <see cref="Live"/>
/// false: it was published once and is not any more. <see cref="Kind"/>: its post kind (the root field key, as Content
/// lists it; null when not listed); <see cref="Type"/>: that kind's schema.org type (NewsArticle, ...), null when unknown,
/// so the page's head and JSON-LD fall back to CreativeWork.
/// </summary>
public sealed record ReferencedPost(string Title, string? Path = null, string? Summary = null, ReferencedImage? Image = null, bool Live = true,
    string? Kind = null, string? Type = null);

/// <summary>A referenced post's lead image: a rendition's address and its size (AMP needs one).</summary>
public sealed record ReferencedImage(string Url, int Width, int Height);

/// <summary>Content's API, through the gateway (with the caller's token and tenant).</summary>
public interface IContentApi
{
    /// <summary>The most posts one page's Reference values are looked up for.</summary>
    public const int MaxReferencedPosts = 24;

    /// <summary>
    /// The posts these Reference values name, by post id (the key of Content's <c>content.posts</c> lookup): resolved
    /// through the lookup (a gone post with its last headline), and each live one read from Content's public lists in
    /// <paramref name="language"/>. An id Content does not answer is left out (the page shows the headline it was picked
    /// with). None by default (a Content API that cannot look them up).
    /// </summary>
    Task<IReadOnlyDictionary<string, ReferencedPost>> ReferencedPostsAsync(IReadOnlyCollection<string> ids, string language, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<string, ReferencedPost>>(new Dictionary<string, ReferencedPost>());

    /// <summary>The post, or null when it does not exist (or the caller may not see it).</summary>
    Task<ContentPost?> GetPostAsync(int postId, CancellationToken ct);

    /// <summary>The published post in a culture, or null when it is not published.</summary>
    Task<PublishedPost?> GetPublishedAsync(string publicId, string? culture, CancellationToken ct);

    /// <summary>
    /// The published post rendered through one of its kind's displays (Content's anonymous
    /// <c>GET /public/{publicId}/render?display=&amp;device=&amp;culture=</c>): a whole HTML document, or null when it is not
    /// published. Used for a design that names a format (<see cref="DesignViews.Format"/>).
    /// </summary>
    Task<string?> RenderPublishedAsync(string publicId, string display, bool amp, string? culture, CancellationToken ct);

    /// <summary>
    /// A page of Content's public lists (<c>GET /public/lists/{language}...</c>): the published posts a post list block
    /// shows, with each one's HTML in a list display for a device. Null: there is no such section, tag or language.
    /// </summary>
    Task<PublicPosts?> ListPublishedAsync(PostListAsk ask, CancellationToken ct);

    /// <summary>
    /// The post's working copy rendered through one of its kind's displays, as the caller (Content's
    /// <c>GET /posts/{id}/render?display=&amp;device=&amp;culture=</c>): a whole HTML document, or null when the post is not there.
    /// </summary>
    Task<string?> RenderPostAsync(int postId, string display, bool amp, string? culture, CancellationToken ct);

    /// <summary>The post's change feed after an event id (hot reload).</summary>
    Task<FeedPage> GetPostEventsAsync(int postId, long after, CancellationToken ct);

    /// <summary>The shared library: the contents the caller may see, newest change first (archived ones left out).</summary>
    Task<IReadOnlyList<LibraryContent>> ListContentsAsync(LibraryFilter filter, CancellationToken ct);

    /// <summary>The categories of a press, with their names.</summary>
    Task<IReadOnlyList<CategoryName>> ListCategoriesAsync(string? pressId, CancellationToken ct);

    /// <summary>One content with its values, or null when it does not exist (or the caller may not see it).</summary>
    Task<LibraryContentDetail?> GetContentAsync(string contentId, CancellationToken ct);

    /// <summary>Uses a library content in the post (Content's <c>POST /posts/{id}/contents</c>), at the post's version.</summary>
    Task AttachContentAsync(int postId, int postVersion, string contentId, int? index, bool required, CancellationToken ct);

    /// <summary>Stops using a content in the post (Content's <c>DELETE /posts/{id}/contents/{contentId}</c>); it stays in the library.</summary>
    Task DetachContentAsync(int postId, int postVersion, string contentId, CancellationToken ct);

    /// <summary>
    /// New values of a content (Content's <c>PUT /contents/{id}</c>: a new revision, by the stage's editors), at the
    /// version the caller saw; <paramref name="values"/> is the whole node.
    /// </summary>
    Task EditContentAsync(string contentId, int version, JsonElement values, CancellationToken ct);

    /// <summary>
    /// Takes the caller's lock of a content for work on this post (Content's <c>POST /contents/{id}/lock</c>), or keeps the
    /// one they hold (<paramref name="refresh"/>: <c>.../lock/refresh</c>, which never takes a lock again once it is lost).
    /// 409 while someone else holds it.
    /// </summary>
    Task<ContentLockAnswer> LockContentAsync(string contentId, int postId, bool refresh, CancellationToken ct);

    /// <summary>The values of the post's kind (Content's <c>PUT /posts/{id}/root</c>), with the root's style kept.</summary>
    Task SetPostRootAsync(int postId, int version, int fieldVersion, JsonElement content, JsonElement style, CancellationToken ct);

    /// <summary>Replaces the post's translation into one language (Content's rules decide who may); no nodes removes it.</summary>
    Task SetPostTranslationAsync(int postId, int version, string language,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, OverlayText>> nodes, CancellationToken ct);
}

/// <summary>
/// A value of a published field version. <see cref="Relation"/>: a Reference value's relation as DynamicFields names it
/// (Mentions, Citation, IsPartOf; null: Mentions, or another kind). <see cref="Rules"/>: null when it has none, or from a
/// DynamicFields without value rules.
/// </summary>
public sealed record FieldValueInfo(string Key, string Label, string Kind, bool Required, bool Multiple, string? SchemaProperty,
    FieldValueForm? Form = null, string? Relation = null, FieldValueRules? Rules = null);

/// <summary>
/// The rules of a value that decide whether it is typed, out of DynamicFields' <c>rules</c> of the value: its formula,
/// when it shows and when it can be changed (<c>FieldRules</c> applies them). DynamicFields' other rules check what was
/// typed, and are its own business.
/// </summary>
public sealed record FieldValueRules(string? Formula = null, FieldCondition? VisibleWhen = null, FieldCondition? EnabledWhen = null);

/// <summary>A condition on a field's values: all of its tests hold or, with <see cref="Match"/> <c>Any</c>, one of them does.</summary>
public sealed record FieldCondition(IReadOnlyList<FieldTest>? Tests = null, string? Match = null);

/// <summary>One test of a condition: the value named by <see cref="Key"/>, DynamicFields' operator (<c>Is</c>, <c>AtLeast</c>, ...) and the operands, as text.</summary>
public sealed record FieldTest(string? Key, string? Op, IReadOnlyList<string>? To = null);

/// <summary>
/// What a form needs to edit a value (DynamicFields' property): its help, limits, a Choice's options, the files an Asset
/// takes, and a Lookup's binding (DynamicFields' JSON, passed on as it is).
/// </summary>
public sealed record FieldValueForm(string? HelpText = null, int? MaxLength = null, decimal? Minimum = null, decimal? Maximum = null,
    IReadOnlyList<string>? Options = null, IReadOnlyList<string>? Accept = null, JsonElement? Lookup = null);

public sealed record FieldStyleInfo(string Key, IReadOnlyList<string> Values, bool Responsive);

/// <summary>
/// A published field version (DynamicFields' <c>GET /fields/{key}/versions/{n}</c>): its values and style tokens, and
/// its title ("Video"), when the snapshot has one, and the dialog that edits its values (<c>editorDialog</c>, a dialog id
/// such as "Module.Media/edit-image"), when the field names one (P28). <see cref="ListsStyles"/> is false when the answer
/// came without the field's list of styles: <see cref="Styles"/> is empty then, and nothing tells which styles it has.
/// </summary>
public sealed record FieldVersionInfo(string Key, int Version, string SchemaType, IReadOnlyList<FieldValueInfo> Values, IReadOnlyList<FieldStyleInfo> Styles,
    string? Title = null, string? EditorDialog = null, bool ListsStyles = true);

/// <summary>A problem DynamicFields found, with its stable issue code and the values its text names (null from an older DynamicFields).</summary>
public sealed record ContentIssue(string Path, string Message, bool Warning = false, string? Code = null, IReadOnlyDictionary<string, string>? Args = null);

public sealed record JsonLdResult(string JsonLd, IReadOnlyList<ContentIssue> Skipped);

/// <summary>A published root post field (DynamicFields' <c>GET /catalog/root-post-fields</c>): a post kind and its static URL prefix.</summary>
public sealed record PostKindInfo(string Key, string Title, string? Description, string SchemaType, string? UrlPrefix, int Version);

/// <summary>DynamicFields' API, through the gateway.</summary>
public interface IFieldsApi
{
    /// <summary>A published field version (immutable, so cached), or null.</summary>
    Task<FieldVersionInfo?> GetFieldVersionAsync(string key, int version, CancellationToken ct);

    /// <summary>
    /// A published field version as DynamicFields' renderer reads it (its values with their kinds and schema.org roles,
    /// and its kind's search and sharing defaults), for the page's head (<c>PageHead</c>); null when DynamicFields has none
    /// or does not answer this caller.
    /// </summary>
    Task<soft.square.net.DynamicFields.Rendering.Model.RenderField?> GetRenderFieldAsync(string key, int version, CancellationToken ct);

    /// <summary>
    /// <see cref="GetRenderFieldAsync"/>, for a caller that must know why there is no field version: null only when
    /// DynamicFields answers that it has none, and <see cref="ExternalApiException"/> when it cannot be read (down, or it
    /// refuses this caller).
    /// </summary>
    Task<soft.square.net.DynamicFields.Rendering.Model.RenderField?> ReadRenderFieldAsync(string key, int version, CancellationToken ct) =>
        GetRenderFieldAsync(key, version, ct);

    /// <summary>The post kinds: the published root post fields, with their URL prefixes.</summary>
    Task<IReadOnlyList<PostKindInfo>> ListPostKindsAsync(CancellationToken ct);

    /// <summary>The issues of a content tree (<c>POST /content/validate</c>); empty when valid.</summary>
    Task<IReadOnlyList<ContentIssue>> ValidateAsync(JsonNode root, CancellationToken ct);

    /// <summary>
    /// The issues of one node's values and style against its published field version (<c>POST /content/validate-node</c>),
    /// without its place in a tree; paths are inside the node (<c>/content/{key}</c>). Null when the version is not published.
    /// </summary>
    Task<IReadOnlyList<ContentIssue>?> ValidateNodeAsync(string field, int fieldVersion, JsonElement content, JsonElement style, CancellationToken ct);

    /// <summary>
    /// The tree's JSON-LD (<c>POST /content/jsonld</c>), or null when DynamicFields cannot be read. <paramref name="names"/>:
    /// the names of the Keyword concepts and Taxonomy terms the values name, by id (a value without one is left out).
    /// </summary>
    Task<JsonLdResult?> BuildJsonLdAsync(JsonNode root, string? url, string? language, IReadOnlyDictionary<string, RenderAsset>? assets,
        IReadOnlyDictionary<string, string>? names, CancellationToken ct);

    /// <summary>
    /// <see cref="BuildJsonLdAsync(JsonNode, string?, string?, IReadOnlyDictionary{string, RenderAsset}?, IReadOnlyDictionary{string, string}?, CancellationToken)"/>
    /// with the posts the Reference values name (DynamicFields' <c>references</c>, by post id; <see cref="ReferencedPost.Path"/>
    /// an absolute address or null), so each goes under its field's relation with its address and headline. Without
    /// them (the default) a reference is a CreativeWork with the headline it was picked with.
    /// </summary>
    Task<JsonLdResult?> BuildJsonLdAsync(JsonNode root, string? url, string? language, IReadOnlyDictionary<string, RenderAsset>? assets,
        IReadOnlyDictionary<string, string>? names, IReadOnlyDictionary<string, ReferencedPost>? references, CancellationToken ct) =>
        BuildJsonLdAsync(root, url, language, assets, names, ct);

    /// <summary>
    /// The embed providers the tenant allows now (DynamicFields' <c>GET /embeds/settings</c>, keys such as <c>youtube</c>);
    /// null when DynamicFields cannot be read (every provider then shows).
    /// </summary>
    Task<IReadOnlySet<string>?> EmbedProvidersAsync(CancellationToken ct) => Task.FromResult<IReadOnlySet<string>?>(null);

    /// <summary>
    /// An embed address's oEmbed text (DynamicFields' <c>GET /embeds/preview</c>, fetched and cached by DynamicFields; plain
    /// text, never the provider's HTML), or null.
    /// </summary>
    Task<soft.square.net.DynamicFields.Rendering.Host.RenderEmbed?> EmbedAsync(string url, CancellationToken ct) =>
        Task.FromResult<soft.square.net.DynamicFields.Rendering.Host.RenderEmbed?>(null);
}

/// <summary>A Keywords concept or a Taxonomies term: its name (in the asked language, for a concept), slug and, for a term, its scheme.</summary>
public sealed record TermInfo(string Id, string Name, string Slug, string? Scheme = null);

/// <summary>
/// The names of what Keyword and Term values name by id: Keywords' <c>GET /concepts/lookup</c> and Taxonomies'
/// <c>GET /terms/lookup</c>, through the gateway. Names only, and both modules are optional: an id either cannot name
/// (not installed, unreachable, refusing the caller, or unknown) is left out of the answer.
/// </summary>
public interface ITermsApi
{
    Task<IReadOnlyDictionary<string, TermInfo>> ConceptsAsync(IReadOnlyCollection<string> ids, string? language, CancellationToken ct);

    Task<IReadOnlyDictionary<string, TermInfo>> TermsAsync(IReadOnlyCollection<string> ids, CancellationToken ct);
}

/// <summary>An Organization unit's names.</summary>
public sealed record UnitName(Guid Id, string NameEn, string NameAr);

/// <summary>A member of a unit: the token subject (Content's assignee ids) and the name to show.</summary>
public sealed record UnitMemberName(string UserId, string DisplayName);

/// <summary>
/// Organization's local directory, through the gateway. Names only, and Organization is optional: both answer empty
/// when it is not installed, cannot be reached or refuses the caller, and the studio then shows ids.
/// </summary>
public interface IOrganizationApi
{
    Task<IReadOnlyList<UnitName>> ListUnitsAsync(CancellationToken ct);

    Task<IReadOnlyList<UnitMemberName>> MembersAsync(Guid unitId, CancellationToken ct);
}

/// <summary>One problem Content (DynamicFields) found: a JSON Pointer into what it checked, the message, and its node.</summary>
public sealed record ContentValidationProblem(string Path, string Message, string? NodeId);

/// <summary>
/// DynamicFields' problems that made Content refuse a step (422), carried through this module as an Ardalis
/// <c>Invalid</c> result whose error code is <see cref="Code"/> (or <c>Code:nodeId</c>), which the endpoints answer with
/// 422 and a <c>problems</c> list, as Content does.
/// </summary>
public static class ProblemErrors
{
    public const string Code = "content.validation-failed";

    public static ValidationError Error(ContentValidationProblem p) =>
        new(p.Path, p.Message, p.NodeId is null ? Code : $"{Code}:{p.NodeId}", ValidationSeverity.Error);

    /// <summary>The problems in a result's validation errors; empty for any other result.</summary>
    public static IReadOnlyList<ContentValidationProblem> Of(IEnumerable<ValidationError> errors) =>
        [.. errors.Where(e => e.ErrorCode == Code || (e.ErrorCode?.StartsWith(Code + ":", StringComparison.Ordinal) ?? false))
            .Select(e => new ContentValidationProblem(e.Identifier ?? "", e.ErrorMessage, e.ErrorCode!.Length > Code.Length ? e.ErrorCode[(Code.Length + 1)..] : null))];
}

/// <summary>Another module's API answered with an error, or could not be reached (<see cref="Status"/> null).</summary>
public sealed class ExternalApiException(string service, int? status, string message, IReadOnlyList<ContentValidationProblem>? problems = null)
    : Exception($"{service}: {(status is { } s ? $"HTTP {s}" : "unreachable")}: {message}")
{
    /// <summary>The <c>problems</c> of a 422, when the answer listed them.</summary>
    public IReadOnlyList<ContentValidationProblem> Problems { get; } = problems ?? [];

    public string Service { get; } = service;
    public int? Status { get; } = status;
    public string Detail { get; } = message;

    public Result<T> ToResult<T>() => Status switch
    {
        401 => Result<T>.Unauthorized(Texts.T("{0} did not accept the caller ({1}).", Service, Detail)),
        403 => Result<T>.Forbidden($"{Service} refused: {Detail}"),
        404 => Result<T>.NotFound($"{Service}: {Detail}"),
        409 => Result<T>.Conflict($"{Service}: {Detail}"),
        422 when Problems.Count > 0 => Result<T>.Invalid([.. Problems.Select(ProblemErrors.Error)]),
        400 or 422 => Result<T>.Invalid(new ValidationError(Service, Detail)),
        _ => Result<T>.Unavailable(Texts.T("{0} is not available: {1}", Service, Detail))
    };
}
