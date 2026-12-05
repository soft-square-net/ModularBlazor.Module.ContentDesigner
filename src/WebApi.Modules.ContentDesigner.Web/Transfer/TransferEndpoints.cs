using System.Text.Json;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Transfer;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Web.Transfer;

// Export and import of post designs and document templates, with the displays they use.

/// <summary>GET /document-templates/{id}/export: the template as a design file.</summary>
public sealed class ExportDocumentTemplate : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/document-templates/{id:int}/export", HandleAsync)
            .RequirePermission(ContentDesignerPermissions.Read)
            .WithName("ContentDesigner_ExportDocumentTemplate")
            .WithSummary("The template as a 'contentdesigner.design' file, with the displays it uses.");

    private static async Task<Results<Ok<DesignExportDto>, ProblemHttpResult>> HandleAsync(int id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ExportDocumentTemplateQuery(id), ct)).ToOkResult();
}

/// <summary>GET /posts/{postId}/design/export: the post's draft design as a design file.</summary>
public sealed class ExportPostDesign : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/posts/{postId:int}/design/export", HandleAsync)
            .RequirePermission(ContentDesignerPermissions.Read)
            .WithName("ContentDesigner_ExportPostDesign")
            .WithSummary("The post's draft design (its four views) as a 'contentdesigner.design' file, with the block templates and displays it uses.");

    private static async Task<Results<Ok<DesignExportDto>, ProblemHttpResult>> HandleAsync(int postId, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ExportPostDesignQuery(postId), ct)).ToOkResult();
}

/// <summary>The body of a preview and an import. <paramref name="Stamp"/>: the preview's, for an import.</summary>
public sealed record ImportRequest(JsonElement File, DesignImportTarget? Target = null, DesignImportChoices? Choices = null, string? Stamp = null);

/// <summary>POST /design-files/preview: what an import would create, update, keep or leave unplaced. Nothing is saved.</summary>
public sealed class PreviewImport : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPost("/design-files/preview", HandleAsync)
            .RequirePermission(ContentDesignerPermissions.Read)
            .WithName("ContentDesigner_PreviewDesignImport")
            .WithSummary("What importing a design file would do: into a post's design (target.postId; needs contentdesigner.arrange on it) " +
                "or as a document template (needs contentdesigner.templates). Nothing is saved.");

    private static async Task<Results<Ok<DesignImportDto>, ProblemHttpResult>> HandleAsync(ImportRequest r, ISender sender, CancellationToken ct) =>
        (await sender.Send(new PreviewImportQuery(r.File, r.Target ?? new(), r.Choices), ct)).ToOkResult();
}

/// <summary>POST /design-files/import: apply a previewed import, all of it or nothing.</summary>
public sealed class ImportDesignFile : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPost("/design-files/import", HandleAsync)
            .RequirePermission(ContentDesignerPermissions.Read)
            .WithName("ContentDesigner_ImportDesignFile")
            .WithSummary("Import a design file as previewed (stamp): a post's design gets a new draft revision, or a document template is " +
                "created or replaced; displays and block templates come with it. 409 if something changed since the preview.");

    private static async Task<Results<Ok<DesignImportDto>, ProblemHttpResult>> HandleAsync(ImportRequest r, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ImportDesignCommand(r.File, r.Target ?? new(), r.Stamp ?? "", r.Choices), ct)).ToOkResult();
}
