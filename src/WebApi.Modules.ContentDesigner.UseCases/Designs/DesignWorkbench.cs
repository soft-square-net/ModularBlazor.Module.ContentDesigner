using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Head;
using soft.square.net.DynamicFields.Rendering.Host;
using RenderContent = soft.square.net.DynamicFields.Rendering.Model.RenderContent;
using RenderField = soft.square.net.DynamicFields.Rendering.Model.RenderField;
using RenderJson = soft.square.net.DynamicFields.Rendering.Model.RenderJson;
using soft.square.net.ContentDesigner.Rendering;
using soft.square.net.ContentDesigner.Rendering.Amp;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.SettingsAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate.Specifications;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

/// <summary>The field versions a post uses: its kind's and each content's.</summary>
public sealed record PostFields(FieldVersionInfo? Kind, IReadOnlyDictionary<string, FieldVersionInfo> Blocks)
{
    public static string Key(string field, int version) => $"{field}@{version}";

    public FieldVersionInfo? Block(string field, int version) => Blocks.GetValueOrDefault(Key(field, version));
}

/// <summary>
/// A published post's document as a reader may see it (<see cref="DesignWorkbench.ReadersAsync"/>). <see cref="Withheld"/>:
/// some node's values are left out because its field's rules could not be read; <see cref="RootWithheld"/>: the post's
/// own values are.
/// </summary>
public sealed record ReaderDocument(JsonElement Document, bool Withheld = false, bool RootWithheld = false);

/// <summary>
/// The names of a post's Keyword and Term values: for the renderer by <see cref="RenderTerm.Key"/> (with their
/// addresses), and for DynamicFields' JSON-LD by id (a concept's name before a term's of the same id).
/// </summary>
public sealed record PostTerms(IReadOnlyDictionary<string, RenderTerm> Render, IReadOnlyDictionary<string, string> Names)
{
    public static PostTerms Empty { get; } = new(new Dictionary<string, RenderTerm>(), new Dictionary<string, string>());

    /// <summary>
    /// The names of one kind's values ("Keyword" or "Term"), by id, for the page's head: Keywords and Taxonomies both
    /// number from 1, so the head takes the two apart.
    /// </summary>
    public IReadOnlyDictionary<string, RenderConcept> Named(string kind)
    {
        var prefix = RenderTerm.Key(kind, "");
        return Render.Where(t => t.Key.StartsWith(prefix, StringComparison.Ordinal))
            .ToDictionary(t => t.Key[prefix.Length..], t => new RenderConcept(t.Value.Name), StringComparer.Ordinal);
    }
}

/// <summary>
/// What the design use cases share: gathering the field versions a post uses (DynamicFields), the checks (the design
/// rules, DynamicFields validation, JSON-LD essentials, the AMP page), and rendering a design to HTML or AMP.
/// </summary>
public sealed class DesignWorkbench(
    IFieldsApi fields,
    IReadRepository<BlockTemplate> blockTemplates,
    IOptions<ContentDesignerOptions> options,
    PageRenderer renderer,
    ITenantContext tenant,
    ITermsApi terms,
    IContentApi? posts = null,
    IBrandingApi? branding = null,
    PublicAssetCheck? publicAssets = null,
    IDisplaysApi? displays = null,
    IReadRepository<StudioSettings>? settings = null)
{
    /// <summary>Whether the tenant's published pages draw their blocks through displays (<see cref="StudioSettings.DrawDisplays"/>; off by default).</summary>
    public async Task<bool> DrawsDisplaysAsync(CancellationToken ct) =>
        settings is not null && await settings.FirstOrDefaultAsync(new StudioSettingsSpec(), ct) is { DrawDisplays: true };

    /// <summary>
    /// What a published design's pages are drawn through, or null: the setting is off, or no displays were kept with the
    /// design (published before they were, or when they could not be read). The page then keeps the block renderers.
    /// </summary>
    public async Task<SavedDisplays?> SavedDisplaysAsync(PostDesign design, CancellationToken ct) =>
        design.PublishedDisplays is { } kept && await DrawsDisplaysAsync(ct) ? new SavedDisplays(Kept(design.PublishedFields).Values, kept) : null;

    /// <summary>What a draft's pages would be drawn through if it were published now; null as <see cref="SavedDisplaysAsync"/>, or when it cannot be read.</summary>
    private async Task<SavedDisplays?> DraftDisplaysAsync(DesignViews views, ContentPost post, CancellationToken ct)
    {
        if (views.Format is not null || !await DrawsDisplaysAsync(ct)) return null;
        return await FieldsToKeepAsync(null, post.Document, default, ct) is { } kept
            && (await DisplaysToKeepAsync(views, kept, post, default, ct)).Displays is { } found ? new SavedDisplays(Kept(kept).Values, found) : null;
    }

    /// <summary>The most posts one post list block shows, and how many when it does not say.</summary>
    public const int MaxListed = 20;
    public const int DefaultListed = 5;

    /// <summary>The most post list blocks of one page that are read; later ones list nothing.</summary>
    public const int MaxPostLists = 10;

    /// <summary>
    /// The posts of every post list block (<c>block.posts</c>) of a document, by block id, from Content's public lists:
    /// the published versions in <paramref name="language"/>, in each block's list display, for the AMP view with
    /// <paramref name="amp"/>, else the default tree (the responsive page is one for every screen). The page's own post
    /// is left out. A block that names nothing (or a section, tag or post that is not there) lists nothing.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, RenderPostList>> PostListsAsync(JsonElement document, IReadOnlyDictionary<string, string> contentIdByNode,
        string publicId, string language, bool amp, CancellationToken ct)
    {
        var lists = new Dictionary<string, RenderPostList>(StringComparer.Ordinal);
        foreach (var block in PostListBlocks(PostDocuments.Blocks(document, contentIdByNode)).Take(MaxPostLists))
        {
            string? Value(string key) =>
                block.Content.ValueKind == JsonValueKind.Object && block.Content.TryGetProperty(key, out var v)
                    ? v.ValueKind switch { JsonValueKind.String => v.GetString()?.Trim() is { Length: > 0 } s ? s : null, JsonValueKind.Number => v.GetRawText(), _ => null }
                    : null;

            var source = Value("source") ?? "latest";
            var key = source switch { "post" => Value("post"), "section" => Value("section"), "tag" => Value("tag"), _ => null };
            var display = PostListText.DisplayOf(Value("display"));
            var count = source == "post" ? 1 : Math.Clamp(int.TryParse(Value("count"), out var n) ? n : DefaultListed, 1, MaxListed);
            // The block's heading is an h2 under the page's h1: the posts under it are h3.
            var level = Value("heading") is null ? 2 : 3;

            PublicPosts? found = null;
            if (posts is not null && source is "latest" or "section" or "tag" or "post" && (source == "latest" || key is not null)
                && !(source == "post" && key == publicId))
            {
                // One more than asked, in case the page's own post is among them. A list Content refuses (a section id
                // that is none, say) or cannot answer now is empty: one block never takes the page down.
                try
                {
                    found = await posts.ListPublishedAsync(new PostListAsk(language, source, key, display, amp ? "amp" : null,
                        source == "post" ? 1 : count + 1, level), ct);
                }
                catch (ExternalApiException) { }
            }

            lists[block.Id] = new RenderPostList(display, level,
                [.. (found?.Items ?? []).Where(i => i.PublicId != publicId).Take(count).Select(i =>
                    new RenderPostItem(i.Title, PublicAddresses.Absolute(SiteBaseUrl, i.Path) ?? i.Path, i.Summary, i.Html))],
                found?.Amp ?? false);
        }
        return lists;
    }

    private static IEnumerable<RenderBlock> PostListBlocks(IReadOnlyList<RenderBlock> blocks) =>
        blocks.SelectMany(b => b.FieldKey == PostListText.FieldKey ? [b] : PostListBlocks(b.Children ?? []));

    public static class Codes
    {
        public const string Content = "content";
        public const string JsonLd = "jsonld";
        public const string Amp = "amp";
        public const string AmpCssBudget = "amp-css-budget";
    }

    /// <summary>The share of AMP's CSS limit from which the checks warn.</summary>
    public const double AmpCssWarnAt = 0.8;

    /// <summary>The values JSON-LD needs at its top (plan section 4.5).</summary>
    public static IReadOnlyList<string> JsonLdEssentials { get; } = ["headline", "image", "datePublished", "author"];

    /// <summary>
    /// The essentials whose absence only warns. A post may have no main image (a news post's is optional in
    /// DynamicFields): whether it needs one is the tenant's SEO policy (Module.Seo), which Content's publish gate applies,
    /// and a kind that requires it is refused by DynamicFields' own validation. The others are always values of the post.
    /// </summary>
    public static IReadOnlySet<string> JsonLdRecommended { get; } = new HashSet<string>(StringComparer.Ordinal) { "image" };

    public BlockRendererRegistry Registry { get; } = BlockRendererRegistry.Default;

    public RenderSettings Settings => new()
    {
        AssetUrlTemplate = PublicAddresses.ForTenant(options.Value.AssetUrlTemplate, tenant),
        Stylesheets = [.. options.Value.Stylesheets.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)]
    };

    /// <summary>The render settings of an AMP page: <see cref="Settings"/> in the tenant's brand (no theme stylesheet there).</summary>
    public async Task<RenderSettings> AmpSettingsAsync(CancellationToken ct) =>
        Settings with { Theme = branding is null ? null : await branding.ThemeAsync(ct) };

    public async Task<PostFields> FieldsAsync(string kind, int kindVersion, IEnumerable<(string Field, int Version)> blocks, CancellationToken ct)
    {
        var kindField = await fields.GetFieldVersionAsync(kind, kindVersion, ct);
        var result = new Dictionary<string, FieldVersionInfo>(StringComparer.Ordinal);
        foreach (var (field, version) in blocks.Distinct())
            if (await fields.GetFieldVersionAsync(field, version, ct) is { } info)
                result[PostFields.Key(field, version)] = info;
        return new PostFields(kindField, result);
    }

    public static IEnumerable<(string, int)> BlockFields(JsonElement document)
    {
        foreach (var node in PostDocuments.Children(document))
        {
            yield return (PostDocuments.Str(node, "schemaId") ?? "", PostDocuments.Int(node, "schemaVersion"));
            foreach (var child in BlockFields(node)) yield return child;
        }
    }

    public async Task<DesignContext> ContextAsync(DesignViews views, ContentPost post, PostFields postFields, CancellationToken ct)
    {
        var templateIds = ViewKinds.All.SelectMany(v => views[v].AllPlacements).Select(p => p.BlockTemplateId).OfType<int>().Distinct().ToList();
        var templates = templateIds.Count == 0 ? [] : await blockTemplates.ListAsync(new BlockTemplatesByIdsSpec(templateIds), ct);

        var styles = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>(StringComparer.Ordinal);
        foreach (var content in post.Contents)
            if (postFields.Block(content.FieldKey, content.FieldVersion) is { } field)
                styles.TryAdd(content.FieldKey, field.Styles.ToDictionary(s => s.Key, s => s.Values, StringComparer.Ordinal));

        return new DesignContext(
            post.Kind,
            post.KindVersion,
            [.. (postFields.Kind?.Values ?? []).Select(v => new KindValue(v.Key, v.Required, v.SchemaProperty))],
            PostDocuments.Contents(post),
            styles,
            templates.ToDictionary(t => t.Id, t => new BlockTemplateRef(t.FieldKey, t.View)),
            key => Registry.Support(key) is var (has, amp) ? new RendererSupport(has, amp) : new RendererSupport(false, true),
            post.HasLegacyRoot,
            options.Value.Ads.MaxSlots,
            KnownBlockTemplate: BlockCatalog.IsTemplate);
    }

    /// <summary>The one problem of a post made from a title and a body only: it blocks publishing, and says what to do.</summary>
    public static DesignProblem LegacyRootProblem(string kind) => new(null, ProblemSeverity.Error, Codes.Content, "/field",
        Texts.T("This post has no '{0}' values: it was made from a title and a body only. Open it in Contents Management and fill in the values of its kind.", kind));

    /// <summary>
    /// Every check of the plan (section 4) for the views asked (all by default): the design rules, then DynamicFields'
    /// validation of the post's document, the JSON-LD essentials and, with the AMP view, the AMP page's own rules.
    /// </summary>
    public async Task<IReadOnlyList<DesignProblem>> CheckAsync(DesignViews views, int designKindVersion, ContentPost post,
        IReadOnlyCollection<ViewKind>? only, string? culture, CancellationToken ct)
        => (await CheckWithJsonLdAsync(views, designKindVersion, post, only, culture, ct)).Problems;

    /// <summary>
    /// <see cref="CheckAsync"/>, with the JSON-LD DynamicFields built (null when it built none: the studio's JSON-LD panel)
    /// and the AMP page's custom CSS size (null when the AMP view was not checked).
    /// </summary>
    public async Task<(IReadOnlyList<DesignProblem> Problems, string? JsonLd, int? AmpCssBytes)> CheckWithJsonLdAsync(DesignViews views, int designKindVersion,
        ContentPost post, IReadOnlyCollection<ViewKind>? only, string? culture, CancellationToken ct)
    {
        var postFields = await FieldsAsync(post.DocumentField, post.KindVersion, BlockFields(post.Document), ct);
        var context = await ContextAsync(views, post, postFields, ct);
        var problems = DesignRules.Check(views, designKindVersion, context, only).ToList();

        var tree = PostDocuments.ToFieldsTree(post.Document);
        var issues = await fields.ValidateAsync(tree, ct);
        if (post.HasLegacyRoot)
        {
            // DynamicFields only says the old root "is not published" (and checks nothing below it): say what to do instead.
            problems.Add(LegacyRootProblem(post.Kind));
            issues = [.. issues.Where(i => i.Path != "/field")];
        }
        foreach (var issue in issues)
            problems.Add(new(null, issue.Warning ? ProblemSeverity.Warning : ProblemSeverity.Error, Codes.Content, issue.Path, issue.Message,
                PostDocuments.NodeAt(post.Document, issue.Path), issue.Code, issue.Args));
        // Files readers could not see (a private Storage folder): the same rule as the publish check.
        if (publicAssets is not null) problems.AddRange(await publicAssets.ProblemsAsync(post, postFields, ct));

        var postTerms = await TermsAsync(post.Document, postFields, culture, ct);
        var jsonLd = await fields.BuildJsonLdAsync(tree, JsonLdUrl(AddressesOf(post, culture)), culture, Assets(post.Document, postFields), postTerms.Names, ct);
        if (jsonLd is null)
            problems.Add(new(null, ProblemSeverity.Warning, Codes.JsonLd, "", Texts.T("DynamicFields built no JSON-LD for the post.")));
        else
            foreach (var missing in MissingEssentials(jsonLd.JsonLd, PublishedAs(postFields)))
                problems.Add(JsonLdRecommended.Contains(missing)
                    ? new(null, ProblemSeverity.Warning, Codes.JsonLd, "/" + missing,
                        Texts.T("The JSON-LD has no '{0}'; search results show the post without it. The SEO policy says whether a post needs one.", missing))
                    : new(null, ProblemSeverity.Error, Codes.JsonLd, "/" + missing, Texts.T("The JSON-LD has no '{0}'; search engines need it.", missing)));

        // Every distinct web page the design publishes (independent views V2): each is rendered, as readers get it, and
        // carries the JSON-LD in its head. The responsive page is one; views with their own tree are one each, and a
        // problem names its view.
        var shown = post with { Document = await ShownAsync(post.Document, ct) };
        if (only is not { Count: > 0 } || only.Any(v => v != ViewKind.Amp))
            problems.AddRange(await OutputProblemsAsync(views, Document(shown, postFields, culture, jsonLd?.JsonLd, postTerms), jsonLd is not null, only, ct,
                await DraftDisplaysAsync(views, post, ct)));

        int? cssBytes = null;
        if (only is not { Count: > 0 } || only.Contains(ViewKind.Amp))
        {
            var amp = await RenderAmpCheckedAsync(views, Document(shown, postFields, culture, null, postTerms), ct);
            cssBytes = amp.CssBytes;
            problems.AddRange(AmpProblems(views, amp));
        }
        return (problems, jsonLd?.JsonLd, cssBytes);
    }

    /// <summary>The display a content shows through when its placement names none.</summary>
    public const string DefaultDisplay = "default";

    /// <summary>The code of a problem of one published web page (independent views V2).</summary>
    public const string OutputCode = "output";

    /// <summary>The code of a problem of a display the pages are drawn through.</summary>
    public const string DisplayCode = "display";

    /// <summary>
    /// The checks of each distinct web page (<see cref="DesignOutputs"/>) of the views asked: it renders, and with
    /// <paramref name="expectJsonLd"/> (DynamicFields built the post's JSON-LD) its <c>&lt;head&gt;</c> carries it. A
    /// problem of a view's own page names that view; one of the responsive page names none (every web view shows it).
    /// With <paramref name="saved"/> the pages are drawn through those displays, as readers get them, and the displays are
    /// checked too: one with a node kind this server cannot draw is an error, one that leaves out a value its block's
    /// field requires a warning.
    /// </summary>
    public async Task<IReadOnlyList<DesignProblem>> OutputProblemsAsync(DesignViews views, RenderDocument document, bool expectJsonLd,
        IReadOnlyCollection<ViewKind>? only, CancellationToken ct, SavedDisplays? saved = null)
    {
        var problems = new List<DesignProblem>();
        if (views.Format is not null) return problems; // Content renders the format's page, and checks it
        RenderDesign design;
        try { design = await RenderDesignAsync(views, ct, document); }
        catch (DomainException) { return problems; } // a link loop: the rules report it
        var drawn = saved?.On(document, Settings);
        foreach (var (kept, kinds) in saved?.Undrawable() ?? [])
            problems.Add(new(null, ProblemSeverity.Error, DisplayCode, "",
                Texts.T("The display «{0}» of {1} uses «{2}», which published pages cannot draw. Choose another display or change it.",
                    kept.Display.Key, kept.Field, string.Join("», «", kinds))));
        foreach (var left in (drawn?.LeftOut(design) ?? []).Where(l => only is not { Count: > 0 } || only.Any(o => o.Key() == l.View))
                     .DistinctBy(l => (l.Block.Id, l.Display, l.Value.Key)))
            problems.Add(new(null, ProblemSeverity.Warning, DisplayCode, "",
                Texts.T("The display «{0}» does not show «{1}», which {2} requires.", left.Display, left.Value.Label, left.Block.FieldKey), left.Block.NodeId));
        var outputs = DesignOutputs.Of(design, drawn);
        foreach (var output in outputs)
        {
            ViewKind? view = ViewKinds.TryParse(output, out var kind) ? kind : null;
            if (only is { Count: > 0 } && (view is { } v
                    ? !only.Any(o => o != ViewKind.Amp && DesignOutputs.OutputOf(design, o.Key(), drawn) == output)
                    : !only.Any(o => o != ViewKind.Amp)))
                continue;
            var at = view is { } named ? "/" + named.Key() : "";
            RenderedPage page;
            try { page = await renderer.RenderViewAsync(document, design, output, Settings, drawn); }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException or JsonException)
            {
                problems.Add(new(view, ProblemSeverity.Error, OutputCode, at, view is { } failed
                    ? Texts.T("The {0} page could not be rendered: {1}", Texts.T(failed.Key()), e.Message)
                    : Texts.T("The responsive page could not be rendered: {0}", e.Message)));
                continue;
            }
            if (expectJsonLd && !HeadHasJsonLd(page.Html))
                problems.Add(new(view, ProblemSeverity.Error, Codes.JsonLd, at, view is { } missing
                    ? Texts.T("The {0} page has no JSON-LD in its head; every page of the post needs the same JSON-LD.", Texts.T(missing.Key()))
                    : Texts.T("The responsive page has no JSON-LD in its head.")));
        }
        return problems;
    }

    /// <summary>Whether a page's <c>&lt;head&gt;</c> holds a JSON-LD script.</summary>
    public static bool HeadHasJsonLd(string html)
    {
        var end = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        return end > 0 && html.AsSpan(0, end).IndexOf("application/ld+json", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>
    /// The AMP page's issues as problems of the AMP view: an issue a part's markup causes names that placement
    /// (<c>/amp/placements/{n}</c>), so the studio can select it; the page's own issues have no path. The custom CSS
    /// warns from <see cref="AmpCssWarnAt"/> of AMP's limit (over it, the AMP rule itself is an error).
    /// </summary>
    public static IEnumerable<DesignProblem> AmpProblems(DesignViews views, RenderedPage amp)
    {
        var placements = views.Resolve(ViewKind.Amp).AllPlacements.ToList();
        var at = "/" + ViewKind.Amp.Key();
        foreach (var issue in amp.AmpIssues)
        {
            var index = issue.Part is { } part ? placements.FindIndex(p => p.Part == part) : -1;
            yield return new(ViewKind.Amp, ProblemSeverity.Error, Codes.Amp, index >= 0 ? $"{at}/placements/{index}" : "", $"AMP ({issue.Rule}): {issue.Message}");
        }
        if (amp.CssBytes <= AmpStyles.MaxBytes && amp.CssBytes >= AmpStyles.MaxBytes * AmpCssWarnAt)
        {
            var percent = (int)Math.Round(100.0 * amp.CssBytes / AmpStyles.MaxBytes);
            yield return new(ViewKind.Amp, ProblemSeverity.Warning, Codes.AmpCssBudget, "",
                Texts.T("The AMP page's CSS is {0:N0} of {1:N0} bytes ({2} %).", amp.CssBytes, AmpStyles.MaxBytes, percent));
        }
    }

    /// <summary>
    /// The AMP page, with each issue a part's markup causes attributed to that part: every shown placement of the AMP view
    /// is rendered alone and its markup checked (<see cref="AmpChecker.CheckFragment"/>). Page issues those explain are
    /// not reported twice.
    /// </summary>
    public async Task<RenderedPage> RenderAmpCheckedAsync(DesignViews views, RenderDocument document, CancellationToken ct)
    {
        var design = await RenderDesignAsync(views, ct, document);
        var page = await renderer.AmpAsync(document, design, await AmpSettingsAsync(ct));

        var hidden = HiddenRegions(design.Amp.Regions);
        var byPart = new List<AmpIssue>();
        foreach (var placement in design.Amp.Placements.Where(p => !p.Hidden && !hidden.Contains(p.RegionId)))
        {
            ct.ThrowIfCancellationRequested();
            var alone = new RenderView([new RenderRegion(CheckRegion, "Section")], [placement with { RegionId = CheckRegion, Order = 0 }]);
            var body = await renderer.RenderBodyAsync(
                ResponsiveMerge.Amp(document, new RenderDesign(RenderView.Empty, RenderView.Empty, RenderView.Empty, alone)), Settings);
            byPart.AddRange(AmpChecker.CheckFragment(body).Select(i => i with { Part = placement.Part }));
        }
        if (byPart.Count == 0) return page;
        var explained = byPart.Select(i => (i.Rule, i.Message)).ToHashSet();
        return page with { AmpIssues = [.. page.AmpIssues.Where(i => !explained.Contains((i.Rule, i.Message))), .. byPart] };
    }

    private const string CheckRegion = "cd-check";

    /// <summary>Regions that are hidden themselves or inside a hidden one.</summary>
    private static HashSet<string> HiddenRegions(IReadOnlyList<RenderRegion> regions)
    {
        var byId = regions.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        bool Hidden(RenderRegion r, int depth) =>
            r.Hidden || (depth < 10 && r.ParentId is { } parent && byId.TryGetValue(parent, out var p) && Hidden(p, depth + 1));
        return [.. regions.Where(r => Hidden(r, 0)).Select(r => r.Id)];
    }

    /// <summary>
    /// What a kind may publish an essential as instead: a Recipe's and a VideoObject's title is their <c>name</c>, a
    /// video's main image its <c>thumbnailUrl</c> and its publishing date its <c>uploadDate</c>.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> EssentialAliases = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["headline"] = "name", ["image"] = "thumbnailUrl", ["datePublished"] = "uploadDate"
    };

    /// <summary>The essentials this kind publishes under their alias (<see cref="EssentialAliases"/>), each with it.</summary>
    private static Dictionary<string, string> PublishedAs(PostFields postFields)
    {
        var values = postFields.Kind?.Values ?? [];
        return EssentialAliases
            .Where(alias => (values.FirstOrDefault(v => v.Key == alias.Key) ??
                (alias.Key == "headline" ? values.FirstOrDefault(v => v.Key == "title") : null))?.SchemaProperty == alias.Value)
            .ToDictionary(StringComparer.Ordinal);
    }

    /// <summary>
    /// The <see cref="JsonLdEssentials"/> the JSON-LD lacks. A property <paramref name="publishedAs"/> names for an
    /// essential stands for it.
    /// </summary>
    public static IEnumerable<string> MissingEssentials(string jsonLd, IReadOnlyDictionary<string, string>? publishedAs = null)
    {
        JsonNode? node;
        try { node = JsonNode.Parse(jsonLd); }
        catch (JsonException) { return JsonLdEssentials; }
        if (node is JsonObject graph && graph["@graph"] is JsonArray items) node = items.FirstOrDefault();
        if (node is JsonArray array) node = array.FirstOrDefault();
        var root = node as JsonObject;
        bool Lacks(string key) => root?[key] is null || root[key] is JsonValue v && v.TryGetValue<string>(out var s) && string.IsNullOrWhiteSpace(s);
        return JsonLdEssentials.Where(key => Lacks(key) && !(publishedAs?.TryGetValue(key, out var alias) == true && !Lacks(alias)));
    }

    private string SiteBaseUrl => PublicAddresses.ForTenant(options.Value.SiteBaseUrl, tenant);

    private PageAddresses Addresses(string publicId, string? permalink, string? sitePath) =>
        PublicAddresses.Of(SiteBaseUrl, PublicAddresses.ForTenant(options.Value.AmpUrlTemplate, tenant), publicId, permalink, sitePath);

    /// <summary>Where a working post's pages will be public, in a culture.</summary>
    public PageAddresses AddressesOf(ContentPost post, string? culture) =>
        Addresses(post.PublicId, post.Permalink, PublicAddresses.SitePathOf(post, culture));

    /// <summary>Where a published post's pages are public, in the culture it was read in.</summary>
    public PageAddresses AddressesOf(PublishedPost post) => Addresses(post.PublicId, post.Permalink, post.CanonicalPath);

    /// <summary>
    /// The canonical URL for JSON-LD: only an absolute http(s) address, which DynamicFields requires. Without
    /// <c>SiteBaseUrl</c> a permalink stays relative, and the JSON-LD then has no url rather than failing.
    /// </summary>
    public static string? JsonLdUrl(PageAddresses addresses) =>
        addresses.Canonical is { } url && PublicAddresses.IsWeb(url) ? url : null;

    /// <summary>The asset values of the document (root and blocks), with their URLs, for JSON-LD.</summary>
    public IReadOnlyDictionary<string, RenderAsset> Assets(JsonElement document, PostFields postFields)
    {
        var settings = Settings;
        return ValueIds(document, postFields, "Asset").ToDictionary(id => id, id =>
        {
            var url = settings.Asset(id, null).Url;
            return new RenderAsset(PublicAddresses.Absolute(SiteBaseUrl, url) ?? url);
        }, StringComparer.Ordinal);
    }

    /// <summary>The ids the document's values of a kind (Asset, Keyword, Term) name, root and blocks, each once.</summary>
    public static IReadOnlyList<string> ValueIds(JsonElement document, PostFields postFields, string valueKind)
    {
        var ids = new List<string>();
        if (postFields.Kind is { } kind)
            ids.AddRange(PostDocuments.AssetIds(PostDocuments.Root(document), kind.Values.Where(v => v.Kind == valueKind).Select(v => v.Key)));

        void Walk(JsonElement node)
        {
            foreach (var child in PostDocuments.Children(node))
            {
                if (postFields.Block(PostDocuments.Str(child, "schemaId") ?? "", PostDocuments.Int(child, "schemaVersion")) is { } field &&
                    child.TryGetProperty("content", out var content))
                    ids.AddRange(PostDocuments.AssetIds(content, field.Values.Where(v => v.Kind == valueKind).Select(v => v.Key)));
                Walk(child);
            }
        }
        Walk(document);
        return [.. ids.Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// The post ids the document's Reference values name (DynamicFields' post references: <c>{ key, text }</c> items),
    /// root and blocks, each once.
    /// </summary>
    public static IReadOnlyList<string> ReferenceIds(JsonElement document, PostFields postFields)
    {
        var ids = new List<string>();
        void Add(JsonElement values, FieldVersionInfo field)
        {
            foreach (var value in field.Values.Where(v => v.Kind == "Reference"))
                ids.AddRange(References.Of(values, value.Key).Select(r => r.Key));
        }
        if (postFields.Kind is { } kind) Add(PostDocuments.Root(document), kind);

        void Walk(JsonElement node, int depth)
        {
            if (depth > 12) return;
            foreach (var child in PostDocuments.Children(node))
            {
                if (postFields.Block(PostDocuments.Str(child, "schemaId") ?? "", PostDocuments.Int(child, "schemaVersion")) is { } field &&
                    child.TryGetProperty("content", out var content))
                    Add(content, field);
                Walk(child, depth + 1);
            }
        }
        Walk(document, 1);
        return [.. ids.Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// The posts the document's Reference values name, from Content (<see cref="IContentApi.ReferencedPostsAsync"/>), in
    /// <paramref name="language"/>; empty without Content or when it cannot answer (each card then shows the headline it was
    /// picked with).
    /// </summary>
    public async Task<IReadOnlyDictionary<string, ReferencedPost>> ReferencesAsync(JsonElement document, PostFields postFields, string language,
        CancellationToken ct)
    {
        var ids = ReferenceIds(document, postFields);
        if (ids.Count == 0 || posts is null) return new Dictionary<string, ReferencedPost>();
        IReadOnlyDictionary<string, ReferencedPost> found;
        try { found = await posts.ReferencedPostsAsync(ids, language, ct); }
        catch (Exception e) when (e is ExternalApiException or HttpRequestException or System.Text.Json.JsonException
                                      || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return new Dictionary<string, ReferencedPost>();
        }
        return await TypedAsync(found, ct);
    }

    /// <summary>
    /// The referenced posts with their kind's schema.org type (DynamicFields' post kinds), so the page's head and JSON-LD
    /// say NewsArticle rather than CreativeWork. A post whose kind is unknown, or a DynamicFields that cannot answer, keeps
    /// no type.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, ReferencedPost>> TypedAsync(IReadOnlyDictionary<string, ReferencedPost> found, CancellationToken ct)
    {
        if (!found.Values.Any(p => p is { Kind.Length: > 0, Type: null })) return found;
        IReadOnlyList<PostKindInfo> kinds;
        try { kinds = await fields.ListPostKindsAsync(ct); }
        catch (Exception e) when (e is ExternalApiException or HttpRequestException or System.Text.Json.JsonException
                                      || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return found;
        }
        var types = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kind in kinds)
            if (kind.SchemaType is { Length: > 0 } type) types.TryAdd(PostKindKeys.Normalize(kind.Key), type);
        return found.ToDictionary(p => p.Key, p => p.Value is { Kind.Length: > 0, Type: null } post
                && types.TryGetValue(PostKindKeys.Normalize(post.Kind), out var type) ? post with { Type = type } : p.Value,
            StringComparer.Ordinal);
    }

    /// <summary>The most embeds whose oEmbed text a page asks DynamicFields for; the rest show the provider's name.</summary>
    public const int MaxEmbeds = 12;

    /// <summary>The addresses the document's Embed values hold (block.embed's <c>url</c>, root and contents), each once.</summary>
    public static IReadOnlyList<string> EmbedUrls(JsonElement document, PostFields postFields)
    {
        var urls = new List<string>();
        void Add(JsonElement values, FieldVersionInfo field)
        {
            if (values.ValueKind != JsonValueKind.Object) return;
            foreach (var value in field.Values.Where(v => v.Kind == "Embed"))
                if (values.TryGetProperty(value.Key, out var v))
                    foreach (var item in v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : Enumerable.Repeat(v, 1))
                        if (item.ValueKind == JsonValueKind.String && item.GetString()?.Trim() is { Length: > 0 } url) urls.Add(url);
        }
        if (postFields.Kind is { } kind) Add(PostDocuments.Root(document), kind);
        void Walk(JsonElement node, int depth)
        {
            if (depth > 12) return;
            foreach (var child in PostDocuments.Children(node))
            {
                if (postFields.Block(PostDocuments.Str(child, "schemaId") ?? "", PostDocuments.Int(child, "schemaVersion")) is { } field &&
                    child.TryGetProperty("content", out var content))
                    Add(content, field);
                Walk(child, depth + 1);
            }
        }
        Walk(document, 1);
        return [.. urls.Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// The document's embeds for the renderer (DynamicFields research #19): each address's oEmbed title and author, and the
    /// providers the tenant allows now. Whatever DynamicFields does not answer is left out: the placeholder then names the
    /// provider, and every provider shows.
    /// </summary>
    public async Task<(IReadOnlyDictionary<string, RenderEmbed>? Embeds, IReadOnlySet<string>? Providers)> EmbedsAsync(JsonElement document,
        PostFields postFields, CancellationToken ct)
    {
        var urls = EmbedUrls(document, postFields);
        if (urls.Count == 0) return (null, null);
        var embeds = new Dictionary<string, RenderEmbed>(StringComparer.Ordinal);
        IReadOnlySet<string>? providers = null;
        try
        {
            providers = await fields.EmbedProvidersAsync(ct);
            foreach (var url in urls.Take(MaxEmbeds))
                if (await fields.EmbedAsync(url, ct) is { } embed) embeds[url] = embed;
        }
        catch (Exception e) when (e is ExternalApiException or HttpRequestException or System.Text.Json.JsonException
                                      || (e is TaskCanceledException && !ct.IsCancellationRequested)) { }
        return (embeds.Count == 0 ? null : embeds, providers);
    }

    /// <summary>A referenced post's address as a reader follows it: absolute under the site, or as Content gave it.</summary>
    private string? PostUrl(ReferencedPost post) =>
        post.Path is not { Length: > 0 } path ? null : SiteBaseUrl.Length > 0 ? PublicAddresses.Absolute(SiteBaseUrl, path) ?? path : path;

    /// <summary>The referenced posts for the renderer's cards (<see cref="RenderDocument.Posts"/>).</summary>
    public IReadOnlyDictionary<string, RenderReferencedPost>? RenderPosts(IReadOnlyDictionary<string, ReferencedPost>? referenced) =>
        referenced is not { Count: > 0 } ? null : referenced.ToDictionary(p => p.Key, p => new RenderReferencedPost(p.Value.Title,
            p.Value.Live ? PostUrl(p.Value) : null, p.Value.Summary,
            p.Value.Image is { } image ? new RenderAsset(PublicAddresses.Absolute(SiteBaseUrl, image.Url) ?? image.Url, image.Width, image.Height) : null,
            p.Value.Live), StringComparer.Ordinal);

    /// <summary>The referenced posts for the page's head (<c>RenderSources.Posts</c>: JSON-LD under each field's relation).</summary>
    public IReadOnlyDictionary<string, RenderPost>? HeadPosts(IReadOnlyDictionary<string, ReferencedPost>? referenced) =>
        referenced is not { Count: > 0 } ? null : referenced.ToDictionary(p => p.Key, p => new RenderPost(p.Value.Title,
            p.Value.Live ? PostUrl(p.Value) : null, p.Value.Summary, Type: p.Value.Type, Live: p.Value.Live), StringComparer.Ordinal);

    /// <summary>DynamicFields' JSON-LD of the tree, with the referenced posts when the document names any.</summary>
    private Task<JsonLdResult?> JsonLdAsync(JsonNode tree, string? url, string? language, IReadOnlyDictionary<string, RenderAsset> assets,
        IReadOnlyDictionary<string, string> names, IReadOnlyDictionary<string, ReferencedPost>? referenced, CancellationToken ct) =>
        JsonLdReferences(referenced) is { } references
            ? fields.BuildJsonLdAsync(tree, url, language, assets, names, references, ct)
            : fields.BuildJsonLdAsync(tree, url, language, assets, names, ct);

    /// <summary>The referenced posts for DynamicFields' JSON-LD (<c>references</c>): only absolute web addresses.</summary>
    public IReadOnlyDictionary<string, ReferencedPost>? JsonLdReferences(IReadOnlyDictionary<string, ReferencedPost>? referenced) =>
        referenced is not { Count: > 0 } ? null : referenced.ToDictionary(p => p.Key, p => p.Value with
        {
            Path = p.Value.Live && PostUrl(p.Value) is { } url && PublicAddresses.IsWeb(url) ? url : null
        }, StringComparer.Ordinal);

    /// <summary>
    /// The names of the document's Keyword values (Keywords, in the page's language) and Term values (Taxonomies), with
    /// their addresses from <see cref="ContentDesignerOptions.KeywordUrlTemplate"/> and
    /// <see cref="ContentDesignerOptions.TermUrlTemplate"/>. An id neither module names is left out.
    /// </summary>
    public async Task<PostTerms> TermsAsync(JsonElement document, PostFields postFields, string? culture, CancellationToken ct)
    {
        var keywordIds = ValueIds(document, postFields, "Keyword");
        var termIds = ValueIds(document, postFields, "Term");
        var authors = AuthorPages(document, postFields, culture);
        if (keywordIds.Count == 0 && termIds.Count == 0 && authors.Count == 0) return PostTerms.Empty;

        var concepts = keywordIds.Count == 0 ? new Dictionary<string, TermInfo>() : await terms.ConceptsAsync(keywordIds, culture, ct);
        var taxonomy = termIds.Count == 0 ? new Dictionary<string, TermInfo>() : await terms.TermsAsync(termIds, ct);

        var render = new Dictionary<string, RenderTerm>(StringComparer.Ordinal);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (kind, found, template) in new[] { ("Keyword", concepts, options.Value.KeywordUrlTemplate), ("Term", taxonomy, options.Value.TermUrlTemplate) })
            foreach (var info in found.Values)
            {
                render[RenderTerm.Key(kind, info.Id)] = new RenderTerm(info.Name, TermUrl(template, info));
                names.TryAdd(info.Id, info.Name); // DynamicFields takes one name per id
            }
        foreach (var (key, author) in authors) render[key] = author;
        return new PostTerms(render, names);
    }

    /// <summary>
    /// The bylines written as text (a root value of kind Text whose schema.org property is <c>author</c>) with their
    /// author pages from <see cref="ContentDesignerOptions.AuthorUrlTemplate"/>, by <see cref="RenderTerm.Key"/> of
    /// <c>Author</c> and "value key:name". None when the setting is empty, or no site is named.
    /// </summary>
    private IEnumerable<(string Key, RenderTerm Author)> Bylines(JsonElement document, PostFields postFields, string? culture)
    {
        var template = options.Value.AuthorUrlTemplate?.Trim();
        if (string.IsNullOrEmpty(template) || postFields.Kind is not { } kind) yield break;
        if (SiteBaseUrl.Length == 0 && template.StartsWith('/')) yield break; // a page of the site, and no site is named
        var root = PostDocuments.Root(document);
        foreach (var value in kind.Values.Where(v => v.Kind == "Text" && v.SchemaProperty == "author"))
        foreach (var name in BlockContext.ValueTexts(root, value.Key, CultureOf(culture)))
        {
            var slug = AuthorSlug(name);
            if (slug.Length == 0) continue;
            var url = PublicAddresses.ForTenant(template, tenant)
                .Replace("{slug}", Uri.EscapeDataString(slug), StringComparison.Ordinal)
                .Replace("{language}", Uri.EscapeDataString(CultureOf(culture)), StringComparison.Ordinal);
            if (SiteBaseUrl.Length > 0) url = PublicAddresses.Absolute(SiteBaseUrl, url) ?? url;
            yield return (RenderTerm.Key("Author", value.Key + ":" + name), new RenderTerm(name, url));
        }
    }

    private List<(string Key, RenderTerm Author)> AuthorPages(JsonElement document, PostFields postFields, string? culture) =>
        [.. Bylines(document, postFields, culture)];

    /// <summary>
    /// A name as the address of its author page, as Content makes it: letters and digits of any script in lower case,
    /// single hyphens between words, at most 80 characters.
    /// </summary>
    public static string AuthorSlug(string name)
    {
        var slug = new System.Text.StringBuilder();
        foreach (var c in name.Normalize(System.Text.NormalizationForm.FormC))
        {
            if (char.IsLetterOrDigit(c)) slug.Append(char.ToLowerInvariant(c));
            else if (slug.Length > 0 && slug[^1] != '-') slug.Append('-');
            if (slug.Length >= 80) break;
        }
        return slug.ToString().Trim('-');
    }

    /// <summary>The bylines' author pages for the head (JSON-LD), by name; null when there are none.</summary>
    private static IReadOnlyDictionary<string, RenderPerson>? Authors(PostTerms terms)
    {
        var authors = new Dictionary<string, RenderPerson>(StringComparer.Ordinal);
        foreach (var (key, term) in terms.Render)
            if (key.StartsWith("Author:", StringComparison.Ordinal))
                authors[term.Name] = new RenderPerson(term.Name, term.Url);
        return authors.Count == 0 ? null : authors;
    }

    /// <summary>A concept's or term's page on the site; null when the setting is empty, or needs a scheme the value has none of.</summary>
    private string? TermUrl(string template, TermInfo info)
    {
        if (string.IsNullOrWhiteSpace(template)) return null;
        if (info.Scheme is null && template.Contains("{scheme}", StringComparison.Ordinal)) return null;
        var url = PublicAddresses.ForTenant(template.Trim(), tenant)
            .Replace("{id}", Uri.EscapeDataString(info.Id), StringComparison.Ordinal)
            .Replace("{slug}", Uri.EscapeDataString(info.Slug), StringComparison.Ordinal)
            .Replace("{scheme}", Uri.EscapeDataString(info.Scheme ?? ""), StringComparison.Ordinal);
        return SiteBaseUrl.Length > 0 ? PublicAddresses.Absolute(SiteBaseUrl, url) : url;
    }

    /// <summary>
    /// The renderer's document of a working post (the studio, the draft preview and the checks), in the culture asked for,
    /// else the tenant's studio default (<see cref="StudioOptions.DefaultCulture"/>, Arabic and right to left by default).
    /// </summary>
    /// <summary>The culture the studio shows: the one asked for, else the tenant's default.</summary>
    public string CultureOf(string? culture) => string.IsNullOrWhiteSpace(culture) ? options.Value.Studio.Culture : culture.Trim();

    public RenderDocument Document(ContentPost post, PostFields postFields, string? culture, string? jsonLd, PostTerms? postTerms = null)
    {
        var language = CultureOf(culture);
        var byNode = post.Contents.GroupBy(c => c.NodeId).ToDictionary(g => g.Key, g => g.First().ContentId, StringComparer.Ordinal);
        var addresses = AddressesOf(post, culture);
        return new RenderDocument(post.Kind, language, PageTitle(post.Document, post.Title), PostDocuments.Root(post.Document).Clone(),
            PostDocuments.Blocks(post.Document, byNode), RenderDocument.DirectionOf(language),
            Description(post.Document), addresses.Canonical, addresses.Amp, jsonLd, Values(postFields), Terms: postTerms?.Render);
    }

    /// <summary>The renderer's document of a published post; <paramref name="nodeIds"/> maps the design's content ids to node ids.</summary>
    public RenderDocument Document(PublishedPost post, IReadOnlyDictionary<string, string> nodeIds, PostFields? postFields, string culture, string? jsonLd,
        PostTerms? postTerms = null)
    {
        var byNode = nodeIds.GroupBy(p => p.Value).ToDictionary(g => g.Key, g => g.First().Key, StringComparer.Ordinal);
        var addresses = AddressesOf(post);
        return new RenderDocument(post.Kind, culture, PageTitle(post.Document, post.Title), PostDocuments.Root(post.Document).Clone(),
            PostDocuments.Blocks(post.Document, byNode), RenderDocument.DirectionOf(culture),
            Description(post.Document), addresses.Canonical, addresses.Amp, jsonLd,
            postFields is null ? null : Values(postFields), Terms: postTerms?.Render);
    }

    /// <summary>
    /// The page's title in the document's language: its headline, else its title value, else the post's title. A
    /// translation is in the document's values; the post's own title stays in the post's language.
    /// </summary>
    private static string PageTitle(JsonElement document, string postTitle) =>
        RootText(document, "headline") ?? RootText(document, "title") ?? postTitle;

    private static string? Description(JsonElement document) => RootText(document, "description");

    private static string? RootText(JsonElement document, string key) =>
        PostDocuments.Root(document) is { ValueKind: JsonValueKind.Object } root && root.TryGetProperty(key, out var value)
            && value.ValueKind == JsonValueKind.String && value.GetString() is { } text && !string.IsNullOrWhiteSpace(text)
            ? text
            : null;

    private static IReadOnlyDictionary<string, RenderValue>? Values(PostFields postFields) =>
        postFields.Kind?.Values.ToDictionary(v => v.Key, v => new RenderValue(v.Kind, v.Label, v.Multiple, v.Relation), StringComparer.Ordinal);

    /// <summary>
    /// The design in the renderer's terms: each view resolved, block templates loaded and, with the
    /// <paramref name="document"/>, each node override told the value it shows (<see cref="NodeValuesAsync"/>), so the
    /// published page carries the overrides the studio's canvas shows.
    /// </summary>
    public async Task<RenderDesign> RenderDesignAsync(DesignViews views, CancellationToken ct, RenderDocument? document = null, bool withoutAds = false)
    {
        var design = await RenderDesignWholeAsync(views, ct, document);
        return withoutAds ? design.Without(BlockCategories.Ads) : design;
    }

    private async Task<RenderDesign> RenderDesignWholeAsync(DesignViews views, CancellationToken ct, RenderDocument? document)
    {
        var ids = ViewKinds.All.SelectMany(v => views.Resolve(v).AllPlacements).Select(p => p.BlockTemplateId).OfType<int>().Distinct().ToList();
        var templates = ids.Count == 0
            ? new Dictionary<int, RenderBlockTemplate>()
            : (await blockTemplates.ListAsync(new BlockTemplatesByIdsSpec(ids), ct))
                .ToDictionary(t => t.Id, t => new RenderBlockTemplate(t.PartOrder, t.HiddenParts, t.Tokens));
        var nodeValues = document is null ? null : await NodeValuesAsync(views, document, ct);

        IReadOnlyList<RenderNodeOverride>? Nodes(Placement p)
        {
            if (p.AllNodes.Count == 0) return null;
            var values = nodeValues?.GetValueOrDefault(p.Part);
            return [.. p.AllNodes.Select(n => new RenderNodeOverride(n.Node, values?.GetValueOrDefault(n.Node), n.Tokens, n.Hidden))];
        }

        RenderView View(ViewKind kind)
        {
            var view = views.Resolve(kind);
            return new RenderView(
                [.. view.AllRegions.Select(r => new RenderRegion(r.Id, r.Kind.ToString(), r.ParentId, r.Order, r.Hidden, r.Span, r.Tokens))],
                [.. view.AllPlacements.Select(p => new RenderPlacement(p.Part, p.RegionId, p.Order, p.Hidden, p.Span, p.Tokens,
                    p.BlockTemplateId is { } id ? templates.GetValueOrDefault(id) : null, p.Display,
                    p.Block is { } block ? new RenderBlockPart(block.Template, block.Data) : null, Nodes(p)))]);
        }
        return new RenderDesign(View(ViewKind.Mobile), View(ViewKind.Tablet), View(ViewKind.Desktop), View(ViewKind.Amp));
    }

    /// <summary>
    /// For each content placement with node overrides (by part), the value each overridden node shows (by node id): the
    /// node's <c>property</c> in the display the placement names (its field's <c>default</c> when it names none), as
    /// DynamicFields publishes it, else DynamicFields' starter display, else its starter layout. Node overrides are the
    /// canvas toolbar's look of one node; the page's block renderers mark each value's element, so a node is found
    /// through its value. A display DynamicFields does not give (down, or an anonymous caller it refuses) falls back the
    /// same way. A part without overrides costs no call.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> NodeValuesAsync(DesignViews views, RenderDocument document,
        CancellationToken ct)
    {
        var blocks = new Dictionary<string, RenderBlock>(StringComparer.Ordinal);
        foreach (var block in document.Contents) { blocks.TryAdd(block.Id, block); blocks.TryAdd(block.NodeId, block); }
        var wanted = new Dictionary<string, List<DisplayRef>>(StringComparer.Ordinal);
        foreach (var view in ViewKinds.All.Select(views.SourceOf).Distinct())
            foreach (var placement in views[view].AllPlacements.Where(p => p.AllNodes.Count > 0))
                if (PartRef.Parse(placement.Part) is { Kind: PartKind.Content } part && blocks.TryGetValue(part.Key, out var block))
                {
                    if (!wanted.TryGetValue(placement.Part, out var refs)) wanted[placement.Part] = refs = [];
                    var display = new DisplayRef(block.FieldKey, block.FieldVersion, placement.Display ?? DefaultDisplay);
                    if (!refs.Contains(display)) refs.Add(display);
                }
        var result = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        if (wanted.Count == 0) return result;

        var asked = wanted.Values.SelectMany(r => r).Distinct().ToList();
        IReadOnlyDictionary<DisplayRef, soft.square.net.DynamicFields.Rendering.Model.ResolvedDisplay?> published;
        try { published = displays is null ? new Dictionary<DisplayRef, soft.square.net.DynamicFields.Rendering.Model.ResolvedDisplay?>() : await displays.ResolveAsync(asked, ct); }
        catch (ExternalApiException) { published = new Dictionary<DisplayRef, soft.square.net.DynamicFields.Rendering.Model.ResolvedDisplay?>(); }

        var trees = new Dictionary<DisplayRef, Dictionary<string, string>>();
        foreach (var display in asked)
        {
            soft.square.net.DynamicFields.Rendering.Model.RenderField? field = null;
            var found = published.GetValueOrDefault(display);
            if (found is null)
            {
                try { field = await fields.GetRenderFieldAsync(display.Field, display.Version, ct); }
                catch (ExternalApiException) { }
            }
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            void Walk(soft.square.net.DynamicFields.Rendering.Model.DisplayNode? node, int depth)
            {
                if (node is null || depth > 32) return;
                if (node.Id is { Length: > 0 } id && node.Property is { Length: > 0 } property
                    && node.Kind == soft.square.net.DynamicFields.Rendering.NodeKinds.Value)
                    map.TryAdd(id, property);
                foreach (var child in node.Nodes ?? []) Walk(child, depth + 1);
            }
            var resolved = found ?? (field is null ? null : soft.square.net.DynamicFields.Rendering.Starters.StarterDisplays.For(field, display.Key));
            if (resolved is not null)
            {
                var t = resolved.Trees;
                foreach (var tree in new[] { t.Default, t.Mobile, t.Tablet, t.Desktop, t.Amp }) Walk(tree, 0);
            }
            else if (field is not null) Walk(soft.square.net.DynamicFields.Rendering.Starters.StarterDisplays.Layout(field), 0);
            trees[display] = map;
        }
        foreach (var (part, refs) in wanted)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var display in refs) foreach (var (node, property) in trees[display]) map.TryAdd(node, property);
            result[part] = map;
        }
        return result;
    }

    /// <summary>
    /// The page a design shows: AMP, or the web page a view is served (<see cref="PageRenderer.RenderViewAsync"/>: the
    /// responsive page while the web views share one tree, else the view's own; no view: the default). With
    /// <paramref name="saved"/> its blocks are drawn through those displays, and it says which pages the design then has.
    /// </summary>
    public async Task<RenderedPage> RenderAsync(DesignViews views, RenderDocument document, bool amp, CancellationToken ct, string? view = null,
        bool withoutAds = false, SavedDisplays? saved = null)
    {
        var whole = await RenderDesignAsync(views, ct, document);
        var design = withoutAds ? whole.Without(BlockCategories.Ads) : whole;
        var drawn = saved?.On(document, Settings);
        var page = amp
            ? await renderer.AmpAsync(document, design, await AmpSettingsAsync(ct))
            : await renderer.RenderViewAsync(document, design, view, Settings, drawn);
        return drawn is null ? page : page with { Outputs = DesignOutputs.Of(whole, drawn) };
    }

    /// <summary>
    /// The distinct web pages the design publishes (<see cref="DesignOutputs.Of"/>): <c>[responsive]</c>, or the web
    /// views whose page differs (<c>[mobile, desktop]</c>). A design shown through a format is one page.
    /// </summary>
    public async Task<IReadOnlyList<string>> OutputsAsync(DesignViews views, CancellationToken ct) =>
        views.Format is not null ? [DesignOutputs.Responsive] : DesignOutputs.Of(await RenderDesignAsync(views, ct));

    /// <summary>
    /// <see cref="OutputsAsync(DesignViews, CancellationToken)"/> of a design being published with these fields and displays:
    /// where its pages are drawn through them, a display that differs by device gives it a page per view.
    /// </summary>
    public async Task<IReadOnlyList<string>> OutputsAsync(DesignViews views, ContentPost post, IReadOnlyList<JsonElement> kept,
        IReadOnlyList<PublishedDisplay>? found, CancellationToken ct)
    {
        if (views.Format is not null || found is null || !await DrawsDisplaysAsync(ct)) return await OutputsAsync(views, ct);
        var document = Document(post, new PostFields(null, new Dictionary<string, FieldVersionInfo>()), null, null);
        return DesignOutputs.Of(await RenderDesignAsync(views, ct, document), new SavedDisplays(Kept(kept).Values, found).On(document, Settings));
    }

    /// <summary>
    /// The ad blocks each distinct web page shows, by kind (<see cref="DesignAds.Counts"/>), for the publish event; empty for
    /// a design shown through a format, which has no blocks of its own.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>>> AdSlotsAsync(DesignViews views, IReadOnlyList<string> outputs, CancellationToken ct) =>
        views.Format is not null ? new Dictionary<string, IReadOnlyDictionary<string, int>>() : DesignAds.Counts(await RenderDesignAsync(views, ct), outputs);

    /// <summary>The draft as a page, with the post's working document and its JSON-LD.</summary>
    public async Task<RenderedPage> RenderDraftAsync(DesignViews views, ContentPost post, bool amp, string? culture, CancellationToken ct,
        string? view = null)
    {
        post = post with { Document = await ShownAsync(post.Document, ct) };
        var postFields = await FieldsAsync(post.DocumentField, post.KindVersion, BlockFields(post.Document), ct);
        var postTerms = await TermsAsync(post.Document, postFields, culture, ct);
        // A working copy is never indexed and has no other languages yet.
        var referenced = await ReferencesAsync(post.Document, postFields, culture ?? "en", ct);
        var head = await HeadAsync(post.Document, postFields, postTerms, culture ?? options.Value.Studio.Culture, AddressesOf(post, culture), null, null, indexable: false, amp, ct,
            referenced);
        var jsonLd = head is not null ? null : await JsonLdAsync(PostDocuments.ToFieldsTree(post.Document), JsonLdUrl(AddressesOf(post, culture)), culture,
            Assets(post.Document, postFields), postTerms.Names, referenced, ct);
        var nodeIds = post.Contents.GroupBy(c => c.NodeId).ToDictionary(g => g.First().ContentId, g => g.Key, StringComparer.Ordinal);
        var (embeds, embedProviders) = await EmbedsAsync(post.Document, postFields, ct);
        var document = Document(post, postFields, culture, jsonLd?.JsonLd, postTerms) with
        {
            PostLists = await PostListsAsync(post.Document, ByNode(nodeIds), post.PublicId, culture ?? "en", amp, ct),
            Head = head,
            Posts = RenderPosts(referenced),
            Embeds = embeds,
            EmbedProviders = embedProviders
        };
        return amp ? await RenderAmpCheckedAsync(views, document, ct) : await RenderAsync(views, document, amp: false, ct, view);
    }

    /// <summary>A design's content-to-node ids, the other way round.</summary>
    public static IReadOnlyDictionary<string, string> ByNode(IReadOnlyDictionary<string, string> nodeIds) =>
        nodeIds.GroupBy(p => p.Value).ToDictionary(g => g.Key, g => g.First().Key, StringComparer.Ordinal);

    /// <summary>
    /// A published design over the published post, with the values a reader may see: <paramref name="readers"/>, which the
    /// public page makes with the design's kept field versions (<see cref="ReadersAsync"/>). DynamicFields may refuse an
    /// anonymous caller (no service client configured): the page then renders without JSON-LD and types root values by
    /// their shape.
    /// </summary>
    public async Task<RenderedPage> RenderPublishedAsync(PublishedDesign design, PublishedPost post, bool amp, string culture, CancellationToken ct,
        IReadOnlyDictionary<string, RenderPostList>? postLists = null, string? view = null, bool withoutAds = false, ReaderDocument? readers = null,
        SavedDisplays? saved = null)
    {
        postLists ??= await PostListsAsync(post.Document, ByNode(design.NodeIds), post.PublicId, culture, amp, ct);
        // The page is in the language its values are in (Content's own render does the same): its lang, Content-Language
        // and og:locale never claim a translation the post does not have.
        var language = post.ValuesLanguage(culture);
        readers ??= await ReadersAsync(null, post.Document, ct);
        post = post with { Document = readers.Document, Title = ReadersTitle(post.Title, post.Document, readers.Document) };
        PostFields? postFields = null;
        PostTerms? postTerms = null;
        JsonLdResult? jsonLd = null;
        PageHeadResult? head = null;
        IReadOnlyDictionary<string, ReferencedPost>? referenced = null;
        (IReadOnlyDictionary<string, RenderEmbed>? Embeds, IReadOnlySet<string>? Providers) embeds = (null, null);
        try
        {
            postFields = await FieldsAsync(post.DocumentField, post.KindVersion, BlockFields(post.Document), ct);
            postTerms = await TermsAsync(post.Document, postFields, language, ct);
            referenced = await ReferencesAsync(post.Document, postFields, language, ct);
            embeds = await EmbedsAsync(post.Document, postFields, ct);
            head = await HeadAsync(post.Document, postFields, postTerms, language, AddressesOf(post), Translations(post), post.OriginalLanguage,
                indexable: true, amp, ct, referenced);
            if (head is null)
                jsonLd = await JsonLdAsync(PostDocuments.ToFieldsTree(post.Document), JsonLdUrl(AddressesOf(post)), language,
                    Assets(post.Document, postFields), postTerms.Names, referenced, ct);
        }
        catch (ExternalApiException) { }
        return await RenderAsync(design.Views,
            Document(post, design.NodeIds, postFields, language, jsonLd?.JsonLd, postTerms) with
            {
                PostLists = postLists, Head = head, Posts = RenderPosts(referenced), Embeds = embeds.Embeds, EmbedProviders = embeds.Providers
            }, amp, ct, view, withoutAds, saved);
    }

    /// <summary>
    /// The published post's address in each language readers can read it in (<c>hreflang</c>): its own language and its
    /// live translations, as absolute addresses. None without <see cref="ContentDesignerOptions.SiteBaseUrl"/>.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Translations(PublishedPost post)
    {
        if (SiteBaseUrl.Length == 0) return null;
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (language, path) in post.Addresses)
            if ((string.Equals(language, post.OriginalLanguage, StringComparison.OrdinalIgnoreCase)
                 || post.Languages.Contains(language, StringComparer.OrdinalIgnoreCase))
                && PublicAddresses.Absolute(SiteBaseUrl, path) is { } url)
                result.TryAdd(language, url);
        return result;
    }

    /// <summary>
    /// A post's document with its fields' value rules applied (DynamicFields' <c>docs/field-rules.md</c>): a value its
    /// "show when" rule hides is not there and a calculated value is computed from the others, whatever was stored for
    /// it. DynamicFields applies them to the head and the JSON-LD itself; a designed page's body is drawn here, from these
    /// values. The stored document when no rule changes it, or when DynamicFields does not answer for its fields: that is
    /// for the studio's preview and checks. A public page takes its values from <see cref="ReadersAsync"/>.
    /// </summary>
    public async Task<JsonElement> ShownAsync(JsonElement document, CancellationToken ct) => await RuledAsync(document, ct) ?? document;

    /// <summary>
    /// <see cref="ShownAsync"/>'s document, or null when no rule changes anything in it (no field has a rule that applies,
    /// or DynamicFields does not answer for its fields): the caller has the stored document already, and the studio's
    /// workspace sends a second one only when there is one.
    /// </summary>
    public async Task<JsonElement?> RuledAsync(JsonElement document, CancellationToken ct)
    {
        if (document.ValueKind != JsonValueKind.Object) return null;
        var stored = PostDocuments.RenderTree(document);
        RenderCatalog catalog;
        try { catalog = await RenderCatalogAsync(stored, ct); }
        catch (Exception e) when (e is ExternalApiException or JsonException) { return null; }
        var shown = soft.square.net.DynamicFields.Rendering.Logic.RenderLogic.Apply(stored, catalog);
        return ReferenceEquals(shown, stored) ? null : PostDocuments.WithValues(document, stored, shown);
    }

    /// <summary>
    /// A published post's document as readers may see it: its fields' value rules applied, also while DynamicFields is
    /// down or refuses an anonymous reader (no service client configured). A field version it does not give is taken as it
    /// was when the design was published (<paramref name="published"/>: <see cref="PostDesign.PublishedFields"/>), so its
    /// rules still apply and a field without rules shows as it is. One that was not kept either (the post moved to another
    /// version since) may hide anything, so that node's values are left out, unless DynamicFields answers that there is no
    /// such version. With no <paramref name="published"/> (a design published before the versions were kept) there is
    /// nothing to go by: values show as they are stored, until the design is published again.
    /// </summary>
    public async Task<ReaderDocument> ReadersAsync(IReadOnlyList<JsonElement>? published, JsonElement document, CancellationToken ct)
    {
        if (document.ValueKind != JsonValueKind.Object) return new ReaderDocument(document);
        var stored = PostDocuments.RenderTree(document);
        var kept = Kept(published);
        var catalog = new RenderCatalog();
        var unknown = new HashSet<(string, int)>();
        var reachable = true;
        foreach (var version in FieldVersionsOf(stored))
        {
            RenderField? field = null;
            var none = false;
            if (reachable)
            {
                try
                {
                    field = await fields.GetRenderFieldAsync(version.Field, version.Version, ct);
                    if (field is null && !kept.ContainsKey(version))
                    {
                        field = await fields.ReadRenderFieldAsync(version.Field, version.Version, ct);
                        none = field is null;
                    }
                }
                catch (ExternalApiException e) { reachable = e.Status is not null; } // one wait for no answer is enough for a page
                catch (JsonException) { }
            }
            field ??= kept.GetValueOrDefault(version);
            if (field is not null) catalog.Add(field);
            else if (!none && published is not null && version.Field != ContentPost.LegacyRoot) unknown.Add(version);
        }

        var shown = soft.square.net.DynamicFields.Rendering.Logic.RenderLogic.Apply(stored, catalog);
        if (unknown.Count > 0) shown = Without(shown, unknown);
        return new ReaderDocument(ReferenceEquals(shown, stored) ? document : PostDocuments.WithValues(document, stored, shown),
            unknown.Count > 0, unknown.Contains((stored.Field, stored.FieldVersion)));
    }

    /// <summary>
    /// The field versions to keep with a design that is being published (<see cref="PostDesign.PublishedFields"/>): those
    /// kept <paramref name="before"/>, those of the post as it is now (<paramref name="working"/>) and those of the version
    /// readers get now (<paramref name="live"/>, which may still be an older one). A version DynamicFields has none of is
    /// kept as one without values, so without rules. Null when one the post is made with now cannot be read: the public
    /// page could not tell what to hide.
    /// </summary>
    public async Task<IReadOnlyList<JsonElement>?> FieldsToKeepAsync(IReadOnlyList<JsonElement>? before, JsonElement working, JsonElement live,
        CancellationToken ct)
    {
        var kept = Kept(before);
        var needed = FieldVersionsOf(working);
        foreach (var version in needed.Union(FieldVersionsOf(live)))
        {
            if (version.Field == ContentPost.LegacyRoot) continue;
            try
            {
                var read = await fields.GetRenderFieldAsync(version.Field, version.Version, ct)
                    ?? await fields.ReadRenderFieldAsync(version.Field, version.Version, ct);
                if (read is not null) kept[version] = read;
                // DynamicFields says it has no such version (or is switched off): what was kept of it stays.
                else kept.TryAdd(version, new RenderField(version.Field, version.Version, "", "", []));
            }
            catch (Exception e) when (e is ExternalApiException or JsonException)
            {
                if (needed.Contains(version) && !kept.ContainsKey(version)) return null;
            }
        }
        return [.. kept.Values.Select(f => JsonSerializer.SerializeToElement(f, RenderJson.Options))];
    }

    /// <summary>
    /// The displays to keep with a design that is being published (<see cref="DisplaysToKeep"/>), for the post as it is
    /// now and as readers get it. <paramref name="kept"/>: the field versions being kept with it (<see cref="FieldsToKeepAsync"/>).
    /// </summary>
    public async Task<KeptDisplays> DisplaysToKeepAsync(DesignViews views, IReadOnlyList<JsonElement> kept, ContentPost post, JsonElement live,
        CancellationToken ct) =>
        displays is null
            ? new KeptDisplays(null)
            : await DisplaysToKeep.ReadAsync(displays, views, Kept(kept),
                post.Contents.GroupBy(c => c.ContentId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().NodeId, StringComparer.Ordinal),
                [.. new[] { post.Document, live }.Where(d => d.ValueKind == JsonValueKind.Object).Select(PostDocuments.RenderTree)], ct);

    /// <summary>
    /// What the field rules backfill keeps with a design that is published already: the versions kept
    /// <paramref name="before"/>, those of the post as readers get it (<paramref name="needed"/>) and those of
    /// <paramref name="also"/> that can be read now. Unlike <see cref="FieldsToKeepAsync"/> it keeps nothing as a field
    /// without rules when DynamicFields says it has no such version: nobody is looking at the page, and a switched-off
    /// DynamicFields answers the same. <c>Problem</c> says why a version of <paramref name="needed"/> has no rules to
    /// keep; null when they all have. A call DynamicFields does not answer at all is thrown.
    /// </summary>
    public async Task<(IReadOnlyList<JsonElement> Fields, string? Problem)> FieldsToBackfillAsync(IReadOnlyList<JsonElement>? before,
        JsonElement needed, JsonElement also, CancellationToken ct)
    {
        var kept = Kept(before);
        var served = FieldVersionsOf(needed);
        string? problem = null;
        foreach (var version in served.Union(FieldVersionsOf(also)))
        {
            if (version.Field == ContentPost.LegacyRoot) continue;
            string trouble;
            try
            {
                if (await fields.ReadRenderFieldAsync(version.Field, version.Version, ct) is { } read)
                {
                    kept[version] = read;
                    continue;
                }
                trouble = Texts.T("DynamicFields has no version {1} of the field «{0}».", version.Field, version.Version);
            }
            catch (Exception e) when (e is ExternalApiException { Status: not null } or JsonException)
            {
                trouble = Texts.T("The rules of its fields could not be read.");
            }
            // What was kept of it before stands, unless that is a publication's note that there was no such version.
            var stands = kept.TryGetValue(version, out var had) && had is not { Title: "", SchemaType: "", Properties.Count: 0 };
            if (!stands && served.Contains(version)) problem ??= trouble;
        }
        return ([.. kept.Values.Select(f => JsonSerializer.SerializeToElement(f, RenderJson.Options))], problem);
    }

    private static Dictionary<(string Field, int Version), RenderField> Kept(IReadOnlyList<JsonElement>? versions)
    {
        var kept = new Dictionary<(string Field, int Version), RenderField>();
        foreach (var json in versions ?? [])
        {
            try
            {
                if (json.Deserialize<RenderField>(RenderJson.Options) is { Key: not null, Properties: not null } field)
                    kept.TryAdd((field.Key, field.Version), field);
            }
            catch (JsonException) { } // as one that was not kept
        }
        return kept;
    }

    private static readonly JsonElement NoValues = JsonSerializer.SerializeToElement(new JsonObject());

    /// <summary>The tree without the values of the nodes made with these field versions; the same instance where nothing goes.</summary>
    private static RenderContent Without(RenderContent node, IReadOnlySet<(string, int)> versions)
    {
        List<RenderContent>? children = null;
        if (node.Children is { Count: > 0 } sent)
            for (var i = 0; i < sent.Count; i++)
            {
                var child = Without(sent[i], versions);
                if (ReferenceEquals(child, sent[i])) continue;
                children ??= [.. sent];
                children[i] = child;
            }
        if (versions.Contains((node.Field, node.FieldVersion))) return node with { Content = NoValues, Children = children ?? node.Children };
        return children is null ? node : node with { Children = children };
    }

    /// <summary>
    /// The post's title in Content, which a page without a headline is titled with. Not for a page whose headline (or
    /// title value) the rules hide: the post's title is that text, in the post's own language whatever language the
    /// values are served in.
    /// </summary>
    private static string ReadersTitle(string title, JsonElement stored, JsonElement readers) =>
        ((string[])["headline", "title"]).Any(key => RootText(stored, key) is not null && RootText(readers, key) is null) ? "" : title;

    private static IReadOnlySet<(string Field, int Version)> FieldVersionsOf(JsonElement document) =>
        document.ValueKind == JsonValueKind.Object ? FieldVersionsOf(PostDocuments.RenderTree(document)) : new HashSet<(string, int)>();

    /// <summary>The field versions of a tree's nodes, each once: every node, as deep as <see cref="PostDocuments.RenderTree"/> goes.</summary>
    private static IReadOnlySet<(string Field, int Version)> FieldVersionsOf(RenderContent root)
    {
        var versions = new HashSet<(string, int)>();
        void Want(RenderContent node)
        {
            versions.Add((node.Field, node.FieldVersion));
            foreach (var child in node.Children ?? []) Want(child);
        }
        Want(root);
        return versions;
    }

    /// <summary>The field versions of a tree's nodes as DynamicFields' renderer reads them; one DynamicFields does not give is left out.</summary>
    private async Task<RenderCatalog> RenderCatalogAsync(RenderContent root, CancellationToken ct)
    {
        var catalog = new RenderCatalog();
        foreach (var (key, version) in FieldVersionsOf(root))
            if (await fields.GetRenderFieldAsync(key, version, ct) is { } field) catalog.Add(field);
        return catalog;
    }

    /// <summary>
    /// The page's head through DynamicFields' <see cref="PageHead"/>, as on Content's pages: the title (the kind's
    /// defaults where the post has none), description, robots, canonical, hreflang, amphtml, Open Graph, X and the
    /// JSON-LD. Files are given by their public addresses, keyword and term values by their names. Null when DynamicFields
    /// gives no field for the post's root (an anonymous caller without the service client): the page then has the
    /// minimal head.
    /// </summary>
    public async Task<PageHeadResult?> HeadAsync(JsonElement document, PostFields postFields, PostTerms terms, string language,
        PageAddresses addresses, IReadOnlyDictionary<string, string>? translations, string? originalLanguage, bool indexable, bool amp,
        CancellationToken ct, IReadOnlyDictionary<string, ReferencedPost>? referenced = null)
    {
        var root = PostDocuments.RenderTree(document);
        var catalog = await RenderCatalogAsync(root, ct);
        if (catalog.Field(root.Field, root.FieldVersion) is null) return null;

        var site = SiteBaseUrl;
        var siteName = options.Value.SiteName is { Length: > 0 } name ? name.Trim() : null;
        var sources = new RenderSources
        {
            Files = Assets(document, postFields).ToDictionary(a => a.Key, a => new RenderFile(a.Value.Url), StringComparer.Ordinal),
            Concepts = terms.Named("Keyword"),
            Terms = terms.Named("Term"),
            Authors = Authors(terms),
            Posts = HeadPosts(referenced)
        };
        var page = new PageInfo
        {
            Url = addresses.Canonical,
            AmpUrl = addresses.Amp,
            AmpEnabled = addresses.Amp is { Length: > 0 },
            Translations = translations is { Count: > 1 } ? translations : null,
            OriginalLanguage = originalLanguage,
            SiteName = siteName,
            Publisher = siteName is null ? null : new RenderPublisher(siteName, site.Length == 0 ? null : site),
            Indexable = indexable
        };
        return PageHead.Build(root, catalog, language, page, sources, amp);
    }
}
