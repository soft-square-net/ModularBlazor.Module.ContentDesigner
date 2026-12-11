using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Lookups;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Data;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Packs;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Web.Lookups;

/// <summary>
/// The module's lookups, served by the host under <c>/api/contentdesigner/lookups/{name}</c> from the tenant's database.
/// Both need <c>contentdesigner.read</c>, like <c>GET /document-templates</c>, and both read plain columns
/// (<see cref="TemplateLookupRow.Query"/>, <see cref="TemplateTagLookupRow.Query"/>): no JSON is read, nothing is loaded
/// into memory. The template library (Studio pane, <c>picker:post-template</c>) lists post templates through these only.
/// <list type="bullet">
/// <item><c>contentdesigner.templates</c>: the tenant's document templates. Key = the template id; text = the Arabic
/// name, else the name (<c>Text("ar")</c>), and the name for <c>Text("en")</c>. Searched on both names, the kind, the
/// tags and both descriptions; ordered by the name. <c>?parent={kind}</c> lists one post kind's templates (the kind is a
/// DynamicFields root field key from <c>dynamicfields.post-kinds</c>).
/// Filters: <c>Kind</c> and <c>PostKind</c> (the same value; <c>PostKind</c> is the template library's name for it),
/// <c>IsDefault</c>, <c>Tags</c> (<c>contains "|news|"</c> matches the whole tag <c>news</c>:
/// <see cref="DocumentTemplate.TagFilterValue"/>), <c>Origin</c> (<c>starter</c>: installed by a pack; <c>mine</c>:
/// made by the caller; <c>tenant</c>: made by someone else in the tenant; <c>in [tenant, mine]</c> for all of the
/// tenant's own).
/// Columns: <c>Kind</c>, <c>IsDefault</c>, <c>Tags</c> (<c>|news|long-read|</c>, empty without tags), <c>Description</c>
/// (Arabic first, else English), <c>PreviewUrl</c> (the curated preview image through Storage, or null), <c>Origin</c>,
/// and hidden for the English UI: <c>NameEn</c> and <c>DescriptionEn</c>.
/// Templates are deleted outright, so a stored key of a deleted template no longer resolves.</item>
/// <item><c>contentdesigner.template-tags</c>: the tags used on the tenant's document templates (the library's tag
/// chips, and the <c>valueLookup</c> of the <c>Tags</c> filter). Key = text = the tag; column <c>Templates</c>, how many
/// templates carry it. A tag no template carries any more no longer resolves.</item>
/// </list>
/// TODO(L1p): turn on Arabic folding on both searches (أ/إ/آ/ا, ة/ه, ى/ي, ؤ/ئ, tashkeel, tatweel) once the Platform's
/// lookup engine has it (<c>SearchOn(..., fold: LookupFold.Arabic)</c> or <c>.FoldArabic()</c>, built in session
/// tl-l1p-platform) and the Module SDK pin in global.json has moved to that release.
/// </summary>
public sealed class ContentDesignerLookups : ILookupModule
{
    public const string Templates = "templates";
    public const string TemplateTags = "template-tags";

    /// <summary>The lookup that a template's kind is picked from (DynamicFields' root fields).</summary>
    public const string PostKinds = "dynamicfields.post-kinds";

    /// <summary>The full name of the tags lookup, for <c>valueLookup</c>.</summary>
    public const string TemplateTagsLookup = "contentdesigner." + TemplateTags;

    public void Register(ILookupBuilder lookups)
    {
        lookups.For<TemplateLookupRow>(Templates)
            .Label("Document templates", "The tenant's document templates (post templates), with their post kind, tags, description and preview.")
            .Permission(ContentDesignerPermissions.Read)
            .Source(TemplateLookupRow.Query)
            .Key(t => t.Id)
            .Text(t => t.NameAr ?? t.Name)
            .Text("ar", t => t.NameAr ?? t.Name)
            .Text("en", t => t.Name)
            .SearchOn(nameof(TemplateLookupRow.NameAr), nameof(TemplateLookupRow.Name), nameof(TemplateLookupRow.Kind),
                nameof(TemplateLookupRow.Tags), nameof(TemplateLookupRow.Description), nameof(TemplateLookupRow.DescriptionEn))
            .OrderBy(t => t.Name)
            .ParentField(nameof(TemplateLookupRow.Kind))
            .FilterOn(nameof(TemplateLookupRow.Kind), "Post kind", PostKinds)
            .FilterOn(nameof(TemplateLookupRow.PostKind), "Post kind", PostKinds)
            .FilterOn(nameof(TemplateLookupRow.IsDefault), "Default")
            .FilterOn(nameof(TemplateLookupRow.Tags), "Tags", TemplateTagsLookup)
            .FilterOn(nameof(TemplateLookupRow.Origin), "Origin")
            .Columns(nameof(TemplateLookupRow.Kind), nameof(TemplateLookupRow.IsDefault), nameof(TemplateLookupRow.Tags),
                nameof(TemplateLookupRow.Description), nameof(TemplateLookupRow.PreviewUrl), nameof(TemplateLookupRow.Origin),
                nameof(TemplateLookupRow.NameEn), nameof(TemplateLookupRow.DescriptionEn))
            .FieldLabel(nameof(TemplateLookupRow.Kind), "ar", "نوع المنشور")
            .FieldLabel(nameof(TemplateLookupRow.PostKind), "ar", "نوع المنشور")
            .FieldLabel(nameof(TemplateLookupRow.IsDefault), "ar", "افتراضي")
            .FieldLabel(nameof(TemplateLookupRow.Tags), "ar", "الوسوم")
            .FieldLabel(nameof(TemplateLookupRow.Origin), "ar", "المصدر")
            .FieldLabel(nameof(TemplateLookupRow.Description), "ar", "الوصف")
            .FieldLabel(nameof(TemplateLookupRow.PreviewUrl), "ar", "المعاينة")
            .ColumnDisplay(nameof(TemplateLookupRow.PreviewUrl), LookupColumnDisplay.Hidden)
            .ColumnDisplay(nameof(TemplateLookupRow.NameEn), LookupColumnDisplay.Hidden)
            .ColumnDisplay(nameof(TemplateLookupRow.DescriptionEn), LookupColumnDisplay.Hidden);

        lookups.For<TemplateTagLookupRow>(TemplateTags)
            .Label("Template tags", "The tags used on the tenant's document templates.")
            .Permission(ContentDesignerPermissions.Read)
            .Source(TemplateTagLookupRow.Query)
            .Key(t => t.Tag)
            .Text(t => t.Tag)
            .SearchOn(nameof(TemplateTagLookupRow.Tag))
            .OrderBy(t => t.Tag)
            .Columns(nameof(TemplateTagLookupRow.Templates))
            .FieldLabel(nameof(TemplateTagLookupRow.Templates), "ar", "القوالب");
    }
}

/// <summary>Values of <see cref="TemplateLookupRow.Origin"/>.</summary>
public static class TemplateOrigins
{
    /// <summary>Installed by a configuration pack (a tenant seed): <see cref="DesignPackContributor.SystemAuthor"/>.</summary>
    public const string Starter = "starter";

    /// <summary>Made by someone in the tenant other than the caller.</summary>
    public const string Tenant = "tenant";

    /// <summary>Made by the caller.</summary>
    public const string Mine = "mine";
}

/// <summary>One row of <c>contentdesigner.templates</c>: a document template, from the columns of <c>document_templates</c>.</summary>
public sealed class TemplateLookupRow
{
    public int Id { get; set; }

    /// <summary>The name (English, or the only one).</summary>
    public string Name { get; set; } = "";

    public string? NameAr { get; set; }

    /// <summary>The name for the English UI (the same as <see cref="Name"/>; a column of its own so a picker has both).</summary>
    public string NameEn { get; set; } = "";

    /// <summary>The post kind (a DynamicFields root field key): the parent, from <c>dynamicfields.post-kinds</c>.</summary>
    public string Kind { get; set; } = "";

    /// <summary>The same as <see cref="Kind"/>, under the template library's filter name.</summary>
    public string PostKind { get; set; } = "";

    public bool IsDefault { get; set; }

    /// <summary>The tags as stored: <c>|news|long-read|</c>, or empty.</summary>
    public string Tags { get; set; } = "";

    /// <summary>The Arabic description, else the English one, else null.</summary>
    public string? Description { get; set; }

    public string? DescriptionEn { get; set; }

    /// <summary>The preview image's address relative to the gateway, or null.</summary>
    public string? PreviewUrl { get; set; }

    /// <summary><see cref="TemplateOrigins"/>: starter, tenant or mine.</summary>
    public string Origin { get; set; } = "";

    /// <summary>The tenant's templates (the tenant filter comes from the module's DbContext), as the caller sees them.</summary>
    public static IQueryable<TemplateLookupRow> Query(IServiceProvider services)
    {
        var db = services.GetRequiredService<ContentDesignerDbContext>();
        var me = services.GetService<IAccessScopes>()?.UserId ?? "";
        var (before, after) = PreviewAddress(services.GetService<IOptions<ContentDesignerOptions>>()?.Value.AssetUrlTemplate);
        const string starter = DesignPackContributor.SystemAuthor;
        return db.DocumentTemplates.AsNoTracking()
            .Select(t => new TemplateLookupRow
            {
                Id = t.Id,
                Name = t.Name,
                NameAr = t.NameAr,
                NameEn = t.Name,
                Kind = t.Kind,
                PostKind = t.Kind,
                IsDefault = t.IsDefault,
                Tags = t.TagList,
                Description = t.DescriptionAr ?? t.Description,
                DescriptionEn = t.Description,
                PreviewUrl = t.PreviewAssetId == null ? null : before + t.PreviewAssetId + after,
                Origin = t.CreatedBy == starter ? TemplateOrigins.Starter : t.CreatedBy == me ? TemplateOrigins.Mine : TemplateOrigins.Tenant
            });
    }

    /// <summary>The asset address template (<c>/api/storage/items/{id}/content</c>) split around its <c>{id}</c>.</summary>
    internal static (string Before, string After) PreviewAddress(string? template)
    {
        template = string.IsNullOrWhiteSpace(template) ? new ContentDesignerOptions().AssetUrlTemplate : template;
        var at = template.IndexOf("{id}", StringComparison.Ordinal);
        return at < 0 ? (template.TrimEnd('/') + "/", "") : (template[..at], template[(at + 4)..]);
    }
}

/// <summary>One row of <c>contentdesigner.template-tags</c>: a tag and how many of the tenant's templates carry it.</summary>
public sealed class TemplateTagLookupRow
{
    public string Tag { get; set; } = "";

    public int Templates { get; set; }

    /// <summary>The tags of the tenant's templates (the tenant filter is the templates', which own the tag rows).</summary>
    public static IQueryable<TemplateTagLookupRow> Query(IServiceProvider services)
    {
        var db = services.GetRequiredService<ContentDesignerDbContext>();
        return db.DocumentTemplates.AsNoTracking()
            .SelectMany(t => t.TagRows)
            .GroupBy(r => r.Tag)
            .Select(g => new TemplateTagLookupRow { Tag = g.Key, Templates = g.Count() });
    }
}
