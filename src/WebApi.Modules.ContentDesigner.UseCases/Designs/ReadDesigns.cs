using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate.Specifications;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

/// <summary>One page of the tenant's post designs, the latest change first; optionally of one kind.</summary>
public sealed record ListDesignsQuery(int Page = 1, int PageSize = 20, string? Kind = null) : IQuery<Result<DesignPage>>;

public sealed class ListDesignsHandler(IReadRepository<PostDesign> designs, IOptions<ContentDesignerOptions> options)
    : IQueryHandler<ListDesignsQuery, Result<DesignPage>>
{
    public async ValueTask<Result<DesignPage>> Handle(ListDesignsQuery query, CancellationToken ct)
    {
        var paging = DesignResults.CheckPage(query.Page, query.PageSize, options.Value.MaxPageSize);
        if (!paging.IsSuccess) return paging.As<DesignPage>();
        var spec = new DesignsPageSpec(query.Page, query.PageSize, PostKindKeys.Normalize(query.Kind));
        var items = await designs.ListAsync(spec, ct);
        return new DesignPage([.. items.Select(DesignSummary.From)], query.Page, query.PageSize, await designs.CountAsync(spec, ct));
    }
}

/// <summary>A post's design.</summary>
public sealed record GetDesignQuery(int PostId) : IQuery<Result<PostDesignDto>>;

public sealed class GetDesignHandler(IReadRepository<PostDesign> designs) : IQueryHandler<GetDesignQuery, Result<PostDesignDto>>
{
    public async ValueTask<Result<PostDesignDto>> Handle(GetDesignQuery query, CancellationToken ct) =>
        await designs.FirstOrDefaultAsync(new DesignByPostSpec(query.PostId), ct) is { } design
            ? PostDesignDto.From(design)
            : Result<PostDesignDto>.NotFound(DesignResults.NoDesign(query.PostId));
}

/// <summary>
/// Run the checks on the draft (all views, or the ones named) against the post as it is now in Content: the design
/// rules, DynamicFields' validation, the JSON-LD essentials and the AMP page. With <see cref="Design"/>, those unsaved
/// views instead of the stored draft (the studio checks while editing).
/// </summary>
public sealed record CheckDesignQuery(int PostId, IReadOnlyList<ViewKind>? Views = null, string? Culture = null, DesignViews? Design = null)
    : IQuery<Result<DesignReport>>;

public sealed class CheckDesignHandler(IReadRepository<PostDesign> designs, IContentApi content, DesignWorkbench workbench)
    : IQueryHandler<CheckDesignQuery, Result<DesignReport>>
{
    public async ValueTask<Result<DesignReport>> Handle(CheckDesignQuery query, CancellationToken ct) =>
        await DesignResults.Calling<DesignReport>(async () =>
        {
            if (query.Design is not null && DesignResults.CheckViews(query.Design, "design") is { IsSuccess: false } partial)
                return partial.As<DesignReport>();
            if (await designs.FirstOrDefaultAsync(new DesignByPostSpec(query.PostId), ct) is not { } design)
                return Result<DesignReport>.NotFound(DesignResults.NoDesign(query.PostId));
            if (await content.GetPostAsync(query.PostId, ct) is not { } post)
                return Result<DesignReport>.NotFound(DesignResults.NoPost(query.PostId));
            var views = query.Design?.Checked() ?? design.Draft;
            var (problems, jsonLd, ampCss) = await workbench.CheckWithJsonLdAsync(views, design.KindVersion, post, query.Views, query.Culture, ct);
            return DesignReport.From(problems, jsonLd, ampCss);
        });
}

/// <summary>The findings of one node's values (<see cref="CheckNodeQuery"/>).</summary>
public sealed record NodeReport(IReadOnlyList<DesignProblem> Problems);

/// <summary>
/// E4: one node's values and style as the studio holds them, not saved yet, checked by DynamicFields against the node's
/// field version. The findings are the check's <c>content</c> findings of that node alone (paths inside the node,
/// <see cref="NodeId"/> as asked), so the studio can show them before the next whole check. Nothing is read from or
/// written to the post: DynamicFields decides what the caller may read. 404 when the field version is not published.
/// </summary>
public sealed record CheckNodeQuery(string Field, int FieldVersion, JsonElement Content, JsonElement? Style = null, string? NodeId = null)
    : IQuery<Result<NodeReport>>;

public sealed class CheckNodeHandler(IFieldsApi fields) : IQueryHandler<CheckNodeQuery, Result<NodeReport>>
{
    public async ValueTask<Result<NodeReport>> Handle(CheckNodeQuery query, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query.Field))
            return Result<NodeReport>.Invalid(new ValidationError(nameof(query.Field), Texts.T("Name the field of the values.")));
        if (query.Content.ValueKind != JsonValueKind.Object)
            return Result<NodeReport>.Invalid(new ValidationError(nameof(query.Content), Texts.T("The values are a JSON object.")));
        var style = query.Style is { ValueKind: JsonValueKind.Object } s ? s : JsonSerializer.SerializeToElement(new { });
        return await DesignResults.Calling<NodeReport>(async () =>
        {
            if (await fields.ValidateNodeAsync(query.Field, query.FieldVersion, query.Content, style, ct) is not { } issues)
                return Result<NodeReport>.NotFound(Texts.T("DynamicFields has no published field '{0}'.", query.Field));
            return new NodeReport([.. issues.Select(i => new DesignProblem(null, i.Warning ? ProblemSeverity.Warning : ProblemSeverity.Error,
                DesignWorkbench.Codes.Content, i.Path, i.Message, query.NodeId, i.Code, i.Args))]);
        });
    }
}

/// <summary>
/// The draft rendered as the responsive page or the AMP page, over the post's working document. With
/// <see cref="Views"/>, those unsaved views instead of the stored draft (the studio's Output pane while editing).
/// </summary>
public sealed record PreviewDesignQuery(int PostId, bool Amp = false, string? Culture = null, DesignViews? Views = null) : IQuery<Result<PreviewDto>>;

public sealed class PreviewDesignHandler(IReadRepository<PostDesign> designs, IContentApi content, DesignWorkbench workbench, DesignRights rights)
    : IQueryHandler<PreviewDesignQuery, Result<PreviewDto>>
{
    public async ValueTask<Result<PreviewDto>> Handle(PreviewDesignQuery query, CancellationToken ct) =>
        await DesignResults.Calling<PreviewDto>(async () =>
        {
            // The Outputs pane shows the generated HTML: it needs contentdesigner.source (read implies it until the tenant tightens).
            if (await rights.RequireHeldAsync(ContentDesignerPermissions.Source, null, ct) is { IsSuccess: false } refused) return refused.As<PreviewDto>();
            if (query.Views is not null && DesignResults.CheckViews(query.Views) is { IsSuccess: false } partial)
                return partial.As<PreviewDto>();
            DesignViews views;
            if (query.Views is { } unsaved) views = unsaved.Checked();
            else if (await designs.FirstOrDefaultAsync(new DesignByPostSpec(query.PostId), ct) is { } design) views = design.Draft;
            else return Result<PreviewDto>.NotFound(DesignResults.NoDesign(query.PostId));

            if (await content.GetPostAsync(query.PostId, ct) is not { } post)
                return Result<PreviewDto>.NotFound(DesignResults.NoPost(query.PostId));
            // A design that names a format shows the post through that page display (Content renders it, as the caller).
            if (views.Format is { } format)
                return await content.RenderPostAsync(query.PostId, format, query.Amp, query.Culture, ct) is { } formatted
                    ? new PreviewDto(formatted, query.Amp, 0, [])
                    : Result<PreviewDto>.NotFound(DesignResults.NoPost(query.PostId));
            var page = await workbench.RenderDraftAsync(views, post.In(workbench.CultureOf(query.Culture)), query.Amp, query.Culture, ct);
            return new PreviewDto(page.Html, page.Amp, page.CssBytes, page.AmpIssues);
        });
}
