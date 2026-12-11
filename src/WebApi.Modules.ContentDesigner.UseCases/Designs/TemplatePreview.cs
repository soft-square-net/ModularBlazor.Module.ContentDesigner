using soft.square.net.WebApi.Modules.ContentDesigner.Core;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate.Specifications;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate.Specifications;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Templates;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

/// <summary>
/// What applying a document template would do to a post's draft (<c>POST /posts/{postId}/design/apply-template?dryRun=true</c>),
/// for the confirmation window (<c>Module.ContentDesigner/apply-post-template</c>). Nothing is saved.
/// </summary>
/// <param name="TemplateId">The template.</param>
/// <param name="TemplateName">Its name (<see cref="DocumentTemplate.Name"/>).</param>
/// <param name="TemplateTitles">Its names per language, Arabic first.</param>
/// <param name="Views">The four views, Mobile to AMP: whether the template is applied to each, and what changes.</param>
/// <param name="Fields">
/// Each content of the post in each view the template is applied to: the display of its field it would show through,
/// and the one it shows through now.
/// </param>
/// <param name="DisplaysKnown">
/// False when the post's contents or the fields' displays could not be read just now (Content or DynamicFields did not
/// answer): <see cref="Fields"/> is then incomplete or has no titles. The apply itself does not need them.
/// </param>
public sealed record ApplyTemplatePreview(
    int TemplateId,
    string TemplateName,
    IReadOnlyDictionary<string, string> TemplateTitles,
    IReadOnlyList<TemplateViewChange> Views,
    IReadOnlyList<TemplateFieldDisplay> Fields,
    bool DisplaysKnown);

/// <summary>One view in a template's dry run.</summary>
/// <param name="View">mobile, tablet, desktop or amp.</param>
/// <param name="Applied">Whether the template is applied to it (all four unless the request named some).</param>
/// <param name="Changed">Whether it would change: its own design, or the view it inherits.</param>
/// <param name="Changes">How many changes (regions and placements added, removed, moved, restyled).</param>
/// <param name="InheritsFrom">The view it would inherit (its key), or null.</param>
/// <param name="InheritsFromBefore">The view it inherits now, or null.</param>
public sealed record TemplateViewChange(string View, bool Applied, bool Changed, int Changes, string? InheritsFrom, string? InheritsFromBefore);

/// <summary>The display one content would show through in one view, after the template (and before it).</summary>
/// <param name="View">mobile, tablet, desktop or amp.</param>
/// <param name="Part">The placement's part, <c>content:{id}</c>.</param>
/// <param name="Field">The content's field (<c>block.image</c>).</param>
/// <param name="Display">The display key it would show through (<c>default</c> when the placement names none).</param>
/// <param name="DisplayBefore">The display key it shows through now.</param>
/// <param name="Placed">
/// Whether the template places it in the view; false: it falls into the body (as every template places no content of
/// one post), through its field's default display.
/// </param>
/// <param name="Changed">Whether the display or the placement changes.</param>
/// <param name="Title">The display's title per language, as DynamicFields gives it; null when unknown.</param>
/// <param name="Published">Whether a revision of the display is published; null when unknown.</param>
/// <param name="Exists">Whether the field has that display; null when unknown. <c>default</c> always resolves.</param>
public sealed record TemplateFieldDisplay(
    string View,
    string Part,
    string Field,
    string Display,
    string? DisplayBefore,
    bool Placed,
    bool Changed,
    IReadOnlyDictionary<string, string>? Title = null,
    bool? Published = null,
    bool? Exists = null);

/// <summary>
/// The dry run of <see cref="ApplyTemplateCommand"/>: the same rights (<c>contentdesigner.arrange</c> on the post), the
/// same version check and the same change (<see cref="PostDesign.WithTemplate"/>), on a copy of the draft. Answers the
/// design as it would be (<see cref="PostDesignDto.Draft"/>; its version is the stored one, to apply with) and the
/// <see cref="PostDesignDto.Preview"/>. The displays are read through <see cref="IDisplaysApi"/> (DynamicFields, through
/// the gateway as the caller), never DynamicFields' data.
/// </summary>
public sealed record PreviewTemplateQuery(int PostId, int Version, int TemplateId, IReadOnlyList<ViewKind>? Views = null) : IQuery<Result<PostDesignDto>>;

public sealed class PreviewTemplateHandler(IReadRepository<PostDesign> designs, IReadRepository<DocumentTemplate> templates, IAccessScopes access,
    DesignRights rights, IDisplaysApi displays) : IQueryHandler<PreviewTemplateQuery, Result<PostDesignDto>>
{
    public async ValueTask<Result<PostDesignDto>> Handle(PreviewTemplateQuery query, CancellationToken ct)
    {
        if (await templates.FirstOrDefaultAsync(new DocumentTemplateByIdSpec(query.TemplateId), ct) is not { } template)
            return Result<PostDesignDto>.NotFound(TemplateResults.NoDocumentTemplate(query.TemplateId));
        if (access.UserId is not { Length: > 0 }) return Result<PostDesignDto>.Unauthorized(Texts.T("Sign in first."));
        if (await designs.FirstOrDefaultAsync(new DesignByPostSpec(query.PostId), ct) is not { } design)
            return Result<PostDesignDto>.NotFound(DesignResults.NoDesign(query.PostId));
        var (allowed, post) = await rights.RequireAndReadAsync(ContentDesignerPermissions.Arrange, query.PostId, ct);
        if (!allowed.IsSuccess) return allowed.As<PostDesignDto>();
        if (design.Version != query.Version)
            return Result<PostDesignDto>.Conflict(DesignResults.Stale(Texts.T("The design of post {0}", query.PostId), design.Version, query.Version));

        var kind = PostDesign.FollowedKind(design.Kind, post?.Kind);
        var after = PostDesign.WithTemplate(design.Draft, kind, template.Kind, template.Views, query.Views);
        var preview = await TemplatePreviews.BuildAsync(template, design.Draft, after, PostDesign.TemplateViews(query.Views), post, displays, ct);
        return PostDesignDto.From(design) with { Kind = kind, Draft = after, BasedOnTemplateId = template.Id, Preview = preview };
    }
}

/// <summary>Builds <see cref="ApplyTemplatePreview"/> from the draft before and after.</summary>
public static class TemplatePreviews
{
    public const string DefaultDisplay = "default";

    public static async Task<ApplyTemplatePreview> BuildAsync(DocumentTemplate template, DesignViews before, DesignViews after,
        IReadOnlyCollection<ViewKind> applied, ContentPost? post, IDisplaysApi displays, CancellationToken ct)
    {
        var views = ViewKinds.All.Select(view =>
        {
            var diff = DesignDiffer.Compare(view, before, after);
            var inheritsBefore = before[view].InheritsFrom?.Key();
            var inheritsAfter = after[view].InheritsFrom?.Key();
            var changes = diff.Changes.Count;
            var changed = changes > 0 || inheritsBefore != inheritsAfter
                || (inheritsAfter is not null && Resolved(before, view) != Resolved(after, view));
            return new TemplateViewChange(view.Key(), applied.Contains(view), changed, changes, inheritsAfter, inheritsBefore);
        }).ToList();

        var fields = new List<TemplateFieldDisplay>();
        var known = post is not null;
        foreach (var view in ViewKinds.All.Where(applied.Contains))
        {
            var was = SafeResolve(before, view);
            var will = SafeResolve(after, view);
            foreach (var content in post?.Contents.OrderBy(c => c.Order) ?? Enumerable.Empty<PostContentInfo>())
            {
                var part = PartRef.Content(content.ContentId).ToString();
                var placedBefore = was?.AllPlacements.FirstOrDefault(p => p.Part == part);
                var placedAfter = will?.AllPlacements.FirstOrDefault(p => p.Part == part);
                var display = placedAfter?.Display ?? DefaultDisplay;
                var displayBefore = placedBefore?.Display ?? DefaultDisplay;
                fields.Add(new TemplateFieldDisplay(view.Key(), part, content.FieldKey, display, displayBefore, placedAfter is not null,
                    display != displayBefore || (placedAfter is null) != (placedBefore is null)));
            }
        }

        // The titles of the displays named, one DynamicFields call per field.
        var lists = new Dictionary<string, IReadOnlyList<DisplayInfo>?>(StringComparer.Ordinal);
        foreach (var field in fields.Select(f => f.Field).Distinct(StringComparer.Ordinal))
        {
            try { lists[field] = await displays.ListAsync(field, ct); }
            catch (Exception e) when (e is ExternalApiException or HttpRequestException) { lists[field] = null; }
            if (lists[field] is null or { Count: 0 }) known = false;
        }
        for (var i = 0; i < fields.Count; i++)
        {
            var f = fields[i];
            if (lists.GetValueOrDefault(f.Field) is not { Count: > 0 } list) continue;
            var info = list.FirstOrDefault(d => string.Equals(d.Key, f.Display, StringComparison.Ordinal));
            fields[i] = f with
            {
                Title = info?.Title,
                Published = info?.Published,
                Exists = info is not null || f.Display == DefaultDisplay
            };
        }

        return new ApplyTemplatePreview(template.Id, template.Name, template.Titles, views, fields, known);
    }

    private static ViewDesign? SafeResolve(DesignViews views, ViewKind view)
    {
        try { return views.Resolve(view); }
        catch (DomainException) { return null; }
    }

    private static string? Resolved(DesignViews views, ViewKind view) =>
        SafeResolve(views, view) is { } design ? System.Text.Json.JsonSerializer.Serialize(design) : null;
}
