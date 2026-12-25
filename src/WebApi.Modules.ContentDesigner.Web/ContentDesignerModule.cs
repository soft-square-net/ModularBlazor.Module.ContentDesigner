using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Contracts;
using soft.square.net.WebApi.Contracts.Providers;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Packs;
using soft.square.net.WebApi.Modules.ContentDesigner.Web.Configurations;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Web;

/// <summary>
/// The module: its manifest (id, name, version, route prefix, default settings, permissions) and its services.
/// This is the composition root (the Ardalis template's Program.cs): the runtime creates it, reads the manifest and
/// calls <see cref="ConfigureServices"/> on the module's own container; the endpoints are in
/// <see cref="ContentDesignerRoutes"/>, mapped under <c>/api/contentdesigner</c>. Tenant data, schema "contentdesigner".
/// </summary>
public sealed class ContentDesignerModule : IRuntimeModule
{
    public ModuleManifest Manifest { get; } = new("contentdesigner", "ContentDesigner", "0.2.0", "contentdesigner")
    {
        Description = "Content Designer: the four-view arrangement of posts (Mobile, Tablet, Desktop, AMP), document and block templates, the design checks, and the server HTML and AMP pages.",
        DefaultSettings = new Dictionary<string, string?>
        {
            ["ContentDesigner:MaxPageSize"] = "100",
            ["ContentDesigner:ApiBaseUrl"] = "http://localhost:5080",
            ["ContentDesigner:SiteBaseUrl"] = "",
            ["ContentDesigner:AmpUrlTemplate"] = "/api/contentdesigner/render/{publicId}/amp",
            ["ContentDesigner:AssetUrlTemplate"] = "/api/storage/items/{id}/content",
            ["ContentDesigner:KeywordUrlTemplate"] = "",
            ["ContentDesigner:TermUrlTemplate"] = "",
            ["ContentDesigner:AuthorUrlTemplate"] = "/{language}/authors/{slug}",
            ["ContentDesigner:Stylesheets"] = "/_content/soft.square.net.UI.MudTail/css/mudtail.min.css,/_content/soft.square.net.UI.MudTail/css/packs/editorial.min.css",
            ["ContentDesigner:RenderCacheMinutes"] = "10",
            ["ContentDesigner:DesignRevisionsKept"] = "50",
            ["ContentDesigner:PublishedDesignRevisionsKept"] = "20",
            ["ContentDesigner:ServiceAuthority"] = "",
            ["ContentDesigner:ServiceClientId"] = "",
            ["ContentDesigner:ServiceClientSecret"] = "",
            ["ContentDesigner:UnitlessEditorPermissions"] = "newsroom.moderate,content.accept,content.publish",
            // contentdesigner.studio.defaultCulture: the culture (and so the direction) a post opens in when it has none.
            ["ContentDesigner:Studio:DefaultCulture"] = "ar",
            // contentdesigner.studio.implyNewPermissions: while true, arrange implies structure and views, read implies source and
            // a tenant admin implies layouts.manage, so nobody loses a command (new studio layout plan, S1). Set false once the
            // tenant has granted the new permissions to the roles it wants.
            ["ContentDesigner:Studio:ImplyNewPermissions"] = "true"
        },
        Permissions = ContentDesignerPermissions.All,
        // Document and block templates in configuration packs; the publish check Content asks before publishing a post
        // (a file in a private Storage folder stops it: soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs.DesignPublishCheck).
        Providers =
        [
            new ModuleProvider(ProviderContracts.ConfigurationPack, DesignPackContributor.ModuleKey),
            new ModuleProvider(ProviderContracts.PublishCheck, soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs.DesignPublishCheck.ProviderKey)
        ]
    };

    public void ConfigureServices(IServiceCollection services, IConfiguration settings) => services.AddServiceConfigs(settings);
}
