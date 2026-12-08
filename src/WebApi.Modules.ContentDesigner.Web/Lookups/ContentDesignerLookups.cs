using soft.square.net.WebApi.Contracts.Lookups;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Web.Lookups;

/// <summary>
/// The module's lookups, served by the host under <c>/api/contentdesigner/lookups/{name}</c> from the tenant's database.
/// <list type="bullet">
/// <item><c>contentdesigner.templates</c>: the tenant's document templates, key = the template id, text = its name (a
/// template has one name, which its author writes in either language), searched on the name and the kind, ordered by
/// the name. <c>?parent={kind}</c> lists one post kind's templates (the kind is a DynamicFields root field key, picked
/// from <c>dynamicfields.post-kinds</c>); the item's <c>parentKey</c> and the <c>Kind</c> column give the kind, and the
/// <c>IsDefault</c> column says whether it is the kind's default. Needs <c>contentdesigner.read</c>, like
/// <c>GET /document-templates</c>. Templates are deleted outright, so a stored key of a deleted template no longer resolves.</item>
/// </list>
/// </summary>
public sealed class ContentDesignerLookups : ILookupModule
{
    public const string Templates = "templates";

    /// <summary>The lookup that a template's kind is picked from (DynamicFields' root fields).</summary>
    public const string PostKinds = "dynamicfields.post-kinds";

    public void Register(ILookupBuilder lookups) =>
        lookups.For<DocumentTemplate>(Templates)
            .Label("Document templates", "The tenant's document templates, with their post kind and whether each is the kind's default.")
            .Permission(ContentDesignerPermissions.Read)
            .Key(t => t.Id)
            .Text(t => t.Name)
            .SearchOn(nameof(DocumentTemplate.Name), nameof(DocumentTemplate.Kind))
            .OrderBy(t => t.Name)
            .ParentField(nameof(DocumentTemplate.Kind))
            .FilterOn(nameof(DocumentTemplate.Kind), "Post kind", PostKinds)
            .FilterOn(nameof(DocumentTemplate.IsDefault), "Default")
            .Columns(nameof(DocumentTemplate.Kind), nameof(DocumentTemplate.IsDefault));
}
