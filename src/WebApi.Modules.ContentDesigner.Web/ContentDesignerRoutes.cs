using Carter;
using Designs = soft.square.net.WebApi.Modules.ContentDesigner.Web.Designs;
using Rendering = soft.square.net.WebApi.Modules.ContentDesigner.Web.Rendering;
using Templates = soft.square.net.WebApi.Modules.ContentDesigner.Web.Templates;
using Transfer = soft.square.net.WebApi.Modules.ContentDesigner.Web.Transfer;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Web;

/// <summary>
/// The module's route table, and its only Carter module (the runtime maps the Carter modules of the entry assembly,
/// under <c>/api/contentdesigner</c>). Every endpoint is listed here once, in the order of the OpenAPI document. A new
/// endpoint: add its class under the resource folder, then one line here.
/// </summary>
public sealed class ContentDesignerRoutes : ICarterModule
{
    public void AddRoutes(IEndpointRouteBuilder app)
    {
        // Problem details for domain rules and lost races, on the module's own groups (module code, unloads with it).
        var designs = app.MapGroup("").WithTags("Designs").AddEndpointFilter<ContentDesignerProblemsFilter>();
        Designs.List.Map(designs);
        Designs.Get.Map(designs);
        Designs.Open.Map(designs);
        Designs.Save.Map(designs);
        Designs.Arrange.Map(designs);
        Designs.ForkView.Map(designs);
        Designs.LinkView.Map(designs);
        Designs.CompareViewWithBase.Map(designs);
        Designs.ResyncView.Map(designs);
        Designs.ApplyTemplate.Map(designs);
        Designs.Check.Map(designs);
        Designs.CheckNode.Map(designs);
        Designs.Preview.Map(designs);
        Designs.Publish.Map(designs);
        Designs.Unpublish.Map(designs);
        Designs.Delete.Map(designs);
        Designs.ListRevisions.Map(designs);
        Designs.GetRevision.Map(designs);
        Designs.DiffDesign.Map(designs);
        Designs.RestoreRevision.Map(designs);
        Designs.Workspace.Map(designs);
        Designs.Events.Map(designs);
        Designs.Library.Map(designs);
        Designs.LibraryItem.Map(designs);
        Designs.AttachContent.Map(designs);
        Designs.DetachContent.Map(designs);
        Designs.EditText.Map(designs);
        Designs.EditContentValues.Map(designs);
        Designs.RemoveContentValue.Map(designs);
        Designs.RemoveContentStyle.Map(designs);
        Designs.LockContent.Map(designs);
        Designs.Kinds.Map(designs);
        Designs.Units.Map(designs);
        Designs.Rights.Map(designs);
        Designs.GetStudioSettings.Map(designs);
        Designs.SetStudioSettings.Map(designs);
        Designs.ListStudioLayoutDefaults.Map(designs);
        Designs.SetStudioLayoutDefault.Map(designs);
        Designs.RestoreStudioLayoutDefault.Map(designs);
        Designs.MigratePageColors.Map(designs);
        Designs.BackfillFieldRules.Map(designs);
        Formats.Suggest.Map(designs);

        var templates = app.MapGroup("").WithTags("Templates").AddEndpointFilter<ContentDesignerProblemsFilter>();
        Templates.ListDocumentTemplates.Map(templates);
        Templates.GetDocumentTemplate.Map(templates);
        Templates.CreateDocumentTemplate.Map(templates);
        Templates.EditDocumentTemplate.Map(templates);
        Templates.DeleteDocumentTemplate.Map(templates);
        Templates.SetDefaultTemplate.Map(templates);
        Templates.SaveDesignAsTemplate.Map(templates);
        Templates.ListBlockTemplates.Map(templates);
        Templates.GetBlockTemplate.Map(templates);
        Templates.CreateBlockTemplate.Map(templates);
        Templates.EditBlockTemplate.Map(templates);
        Templates.DeleteBlockTemplate.Map(templates);
        Templates.SaveBlockAsTemplate.Map(templates);
        Templates.MigrateBlockTemplates.Map(templates);
        Templates.RevertBlockTemplateMigration.Map(templates);

        var transfer = app.MapGroup("").WithTags("Transfer").AddEndpointFilter<ContentDesignerProblemsFilter>();
        Transfer.ExportDocumentTemplate.Map(transfer);
        Transfer.ExportPostDesign.Map(transfer);
        Transfer.PreviewImport.Map(transfer);
        Transfer.ImportDesignFile.Map(transfer);

        var rendering = app.MapGroup("").WithTags("Rendering").AddEndpointFilter<ContentDesignerProblemsFilter>();
        Rendering.RenderPage.Map(rendering);
        Rendering.RenderAmpPage.Map(rendering);
    }
}
