namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases;

/// <summary>Module settings (section <c>ContentDesigner</c>; defaults in the manifest, changed on the Host Modules page).</summary>
public sealed class ContentDesignerOptions
{
    /// <summary>The largest page a list returns.</summary>
    public int MaxPageSize { get; set; } = 100;

    /// <summary>
    /// The gateway's internal address, where this module calls Content and DynamicFields (<c>{ApiBaseUrl}/api/content/...</c>).
    /// Always over HTTP: modules load in isolated contexts and never call each other in process.
    /// </summary>
    public string ApiBaseUrl { get; set; } = "http://localhost:5080";

    /// <summary>
    /// A post that is in no unit yet may be arranged and published only by the moderator and the Desk: besides the
    /// ContentDesigner permission, the caller needs one of these on the post's press or categories (comma separated).
    /// </summary>
    public string UnitlessEditorPermissions { get; set; } = "newsroom.moderate,content.accept,content.publish";

    /// <summary>
    /// The public site's address. Set: a post's canonical link is it plus the post's site path (<c>/{prefix}/{slug}</c>,
    /// Content's <c>canonicalPath</c>). Empty: the canonical link is Content's permalink as is. <c>{tenant}</c> is the
    /// tenant's id.
    /// </summary>
    public string SiteBaseUrl { get; set; } = "";

    /// <summary>
    /// The publication's name, as Content's <c>Render:SiteName</c>: <c>{site}</c> in page titles, <c>og:site_name</c> and
    /// the JSON-LD <c>publisher</c> of designed pages. Empty: none of them.
    /// </summary>
    public string SiteName { get; set; } = "";

    /// <summary>
    /// The AMP page's address; <c>{publicId}</c> is the post's public id, <c>{slug}</c> the last segment of its site path,
    /// <c>{tenant}</c> the tenant's id. Left at the default while <see cref="SiteBaseUrl"/> is set, a post with a site
    /// path links the site's <c>/amp/{publicId}/{slug}</c> instead.
    /// </summary>
    public string AmpUrlTemplate { get; set; } = DefaultAmpUrlTemplate;

    /// <summary>This module's own anonymous AMP render route.</summary>
    public const string DefaultAmpUrlTemplate = "/api/contentdesigner/render/{publicId}/amp";

    /// <summary>The URL of an asset (a Storage file id); <c>{id}</c> is the id, <c>{tenant}</c> the tenant's id.</summary>
    public string AssetUrlTemplate { get; set; } = "/api/storage/items/{id}/content";

    /// <summary>
    /// The address of a keyword's page (a Keywords concept), linked from the keywords a page shows: <c>{slug}</c> is the
    /// concept's slug, <c>{id}</c> its id, <c>{tenant}</c> the tenant's id; a path goes after <see cref="SiteBaseUrl"/>.
    /// Empty (the default): keywords show as text.
    /// </summary>
    public string KeywordUrlTemplate { get; set; } = "";

    /// <summary>
    /// The address of a term's page (a Taxonomies term), as <see cref="KeywordUrlTemplate"/>, with <c>{scheme}</c> the
    /// term's scheme key. Empty (the default): terms show as text.
    /// </summary>
    public string TermUrlTemplate { get; set; } = "";

    /// <summary>
    /// The address of an author's page, linked from a byline written as text: <c>{slug}</c> is the name as a slug,
    /// <c>{language}</c> the page's language, <c>{tenant}</c> the tenant's id; a path goes after
    /// <see cref="SiteBaseUrl"/>, and without that setting there is no link. The default is the Site module's author page;
    /// empty: bylines show as text.
    /// </summary>
    public string AuthorUrlTemplate { get; set; } = "/{language}/authors/{slug}";

    /// <summary>The canonical page's stylesheets, comma separated (MudTail's core and its editorial pack).</summary>
    public string Stylesheets { get; set; } =
        "/_content/soft.square.net.UI.MudTail/css/mudtail.min.css,/_content/soft.square.net.UI.MudTail/css/packs/editorial.min.css";

    /// <summary>
    /// How many revisions of a post's design are kept (the newest); older ones are dropped after the next change. At
    /// least 1.
    /// </summary>
    public int DesignRevisionsKept { get; set; } = 50;

    /// <summary>
    /// How many published revisions are kept besides those (the newest publications), so the history still reaches what
    /// the public saw after many saves. At least 1: the live design's revision is never dropped.
    /// </summary>
    public int PublishedDesignRevisionsKept { get; set; } = 20;

    /// <summary>How long a rendered public page stays cached, in minutes (0: not cached).</summary>
    public int RenderCacheMinutes { get; set; } = 10;

    /// <summary>
    /// Optional service client (client credentials) for public renders: an anonymous visitor cannot read DynamicFields,
    /// so without it a public page renders without JSON-LD and with root values typed by their shape.
    /// </summary>
    public string ServiceAuthority { get; set; } = "";
    public string ServiceClientId { get; set; } = "";
    public string ServiceClientSecret { get; set; } = "";

    /// <summary>The designer studio's settings (<c>ContentDesigner:Studio:*</c>, the tenant setting <c>contentdesigner.studio.*</c>).</summary>
    public StudioOptions Studio { get; set; } = new();

    /// <summary>The design checks of ad slots (<c>ContentDesigner:Ads:*</c>).</summary>
    public AdsOptions Ads { get; set; } = new();
}

/// <summary>The design checks of ad slots; the ads module's own policy is the truth, these warn early.</summary>
public sealed class AdsOptions
{
    public const int DefaultMaxSlotsPerView = 6;

    /// <summary>More ad slots than this in one view is the <c>ad-too-many</c> warning (<c>ContentDesigner:Ads:MaxSlotsPerView</c>).</summary>
    public int MaxSlotsPerView { get; set; } = DefaultMaxSlotsPerView;

    /// <summary>The limit, or the default when it is not a positive number.</summary>
    public int MaxSlots => MaxSlotsPerView > 0 ? MaxSlotsPerView : DefaultMaxSlotsPerView;
}

/// <summary>The designer studio's settings.</summary>
public sealed class StudioOptions
{
    public const string DefaultCultureFallback = "ar";

    /// <summary>
    /// The culture a post opens in when the request names none (<c>contentdesigner.studio.defaultCulture</c>): Arabic,
    /// and so right to left, unless the tenant changes it (template library plan, decision 1). The order is the post's
    /// own (the culture asked for), then this, then <see cref="DefaultCultureFallback"/>.
    /// </summary>
    public string DefaultCulture { get; set; } = DefaultCultureFallback;

    /// <summary>The default culture, trimmed; <see cref="DefaultCultureFallback"/> when it is empty.</summary>
    public string Culture => string.IsNullOrWhiteSpace(DefaultCulture) ? DefaultCultureFallback : DefaultCulture.Trim();

    /// <summary>
    /// True (the default): a caller who holds <c>contentdesigner.arrange</c> also holds <c>structure</c> and <c>views</c>, one
    /// who holds <c>read</c> also holds <c>source</c>, and a tenant admin also holds <c>layouts.manage</c>, so nobody loses
    /// a command when the new permissions arrive (<see cref="ContentDesignerPermissions.ImpliedBy"/>). A tenant that has
    /// granted the new permissions to the roles it wants sets it to false.
    /// </summary>
    public bool ImplyNewPermissions { get; set; } = true;
}
