using soft.square.net.WebApi.Modules.ContentDesigner.Core;
using soft.square.net.ContentDesigner.Rendering.Amp;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

/// <summary>The published state of a design: its views, the kind version and content revisions it was checked against.</summary>
public sealed record PublishedDesignDto(int DesignVersion, DesignViews Views, int KindVersion, IReadOnlyDictionary<string, int> Pins,
    string PublishedBy, DateTimeOffset PublishedAt)
{
    public static PublishedDesignDto? From(PublishedDesign? published) => published is null ? null :
        new(published.DesignVersion, published.Views, published.KindVersion, published.Pins, published.PublishedBy, published.PublishedAt);
}

/// <summary>A post's design as the API returns it. <see cref="Version"/> goes back with every change.</summary>
public sealed record PostDesignDto(
    int Id,
    int PostId,
    string PublicId,
    string Kind,
    int KindVersion,
    int? BasedOnTemplateId,
    DesignViews Draft,
    PublishedDesignDto? Published,
    int Version,
    string CreatedBy,
    DateTimeOffset CreatedAt,
    string UpdatedBy,
    DateTimeOffset UpdatedAt)
{
    /// <summary>
    /// Only in the answer of a template's dry run (<c>apply-template?dryRun=true</c>): what applying it would change.
    /// The <see cref="Draft"/> is then the draft as it would be, and nothing was saved.
    /// </summary>
    public ApplyTemplatePreview? Preview { get; init; }

    public static PostDesignDto From(PostDesign d) =>
        new(d.Id, d.PostId, d.PublicId, d.Kind, d.KindVersion, d.BasedOnTemplateId, d.Draft, PublishedDesignDto.From(d.Published),
            d.Version, d.CreatedBy, d.CreatedAt, d.UpdatedBy, d.UpdatedAt);
}

public sealed record DesignSummary(int Id, int PostId, string PublicId, string Kind, bool Published, int? PublishedVersion,
    int Version, string UpdatedBy, DateTimeOffset UpdatedAt)
{
    public static DesignSummary From(PostDesign d) =>
        new(d.Id, d.PostId, d.PublicId, d.Kind, d.Published is not null, d.Published?.DesignVersion, d.Version, d.UpdatedBy, d.UpdatedAt);
}

public sealed record DesignPage(IReadOnlyList<DesignSummary> Items, int Page, int PageSize, int Total);

/// <summary>
/// The checks' findings: <see cref="Valid"/> when there is no error (warnings do not block publication). <see cref="JsonLd"/>
/// is the post's JSON-LD as DynamicFields built it for the check (null when it built none), for the studio's JSON-LD panel.
/// <see cref="AmpCssBytes"/>: the AMP page's custom CSS size (null when the AMP view was not checked), of <see cref="AmpCssLimit"/>.
/// </summary>
public sealed record DesignReport(bool Valid, int Errors, int Warnings, IReadOnlyList<DesignProblem> Problems, string? JsonLd = null,
    int? AmpCssBytes = null, int AmpCssLimit = soft.square.net.ContentDesigner.Rendering.Amp.AmpStyles.MaxBytes)
{
    public static DesignReport From(IReadOnlyList<DesignProblem> problems, string? jsonLd = null, int? ampCssBytes = null)
    {
        var errors = problems.Count(p => p.Severity == ProblemSeverity.Error);
        return new(errors == 0, errors, problems.Count - errors, problems, jsonLd, ampCssBytes);
    }
}

/// <summary>A rendered page for the studio's Output pane: the HTML, and for AMP its CSS size and broken rules.</summary>
public sealed record PreviewDto(string Html, bool Amp, int CssBytes, IReadOnlyList<AmpIssue> AmpIssues);

/// <summary>Small helpers the design use cases share.</summary>
public static class DesignResults
{
    public static Result CheckPage(int page, int pageSize, int maxPageSize) =>
        page < 1 ? Result.Invalid(new ValidationError(nameof(page), Texts.T("The page starts at 1.")))
        : pageSize < 1 || pageSize > maxPageSize ? Result.Invalid(new ValidationError(nameof(pageSize), Texts.T("The page size is 1 to {0}.", maxPageSize)))
        : Result.Success();

    /// <summary>Invalid (400) unless the request holds all four views, each whole.</summary>
    public static Result CheckViews(DesignViews? views, string field = "views")
    {
        var missing = DesignViews.Incomplete(views);
        return missing.Count == 0 ? Result.Success()
            : Result.Invalid(new ValidationError(field, Texts.T("The design needs all four views, each with whole regions and placements; missing or incomplete: {0}.",
                string.Join(", ", missing.Select(v => v.Key())))));
    }

    public static string NoDesign(int postId) => Texts.T("Post {0} has no design yet; open it in the designer first.", postId);

    /// <summary><paramref name="what"/> is already in the caller's language.</summary>
    public static string Stale(string what, int current, int read) =>
        Texts.T("{0} is at version {1}, not {2}; reload it and try again.", what, current, read);

    public static string NoPost(int postId) => Texts.T("Post {0} does not exist in Content, or you may not see it.", postId);

    /// <summary>Runs a call to another module, turning its failure into a result.</summary>
    public static async Task<Result<T>> Calling<T>(Func<Task<Result<T>>> call)
    {
        try { return await call(); }
        catch (ExternalApiException e) { return e.ToResult<T>(); }
    }
}
