using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using soft.square.net.ContentDesigner.Rendering;
using soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Events;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Web.Configurations;

public static class ServiceConfigs
{
    /// <summary>
    /// Everything the module registers, in the module's own container (never the host's): settings, data access, any
    /// services the use cases share, and the mediator with every handler.
    /// </summary>
    public static IServiceCollection AddServiceConfigs(this IServiceCollection services, IConfiguration settings)
    {
        services.Configure<ContentDesignerOptions>(settings.GetSection("ContentDesigner"));
        services.AddInfrastructureServices();

        // Shared by the design use cases: the page renderer (HtmlRenderer over the Rendering components) and the workbench.
        services.AddScoped(sp => new PageRenderer(sp, sp.GetRequiredService<ILoggerFactory>()));
        services.AddScoped<PublicAssetCheck>(); // files in private folders: the studio's Check and the publish check
        services.AddScoped<DesignWorkbench>();
        // Content's publish gate asks it (the manifest declares the provider).
        services.AddScoped<soft.square.net.WebApi.Contracts.Publishing.IPublishCheck, DesignPublishCheck>();
        services.AddScoped<DesignRights>();
        services.AddScoped<PublishGate>();
        services.AddScoped<soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Transfer.DesignImporter>();
        // Configuration packs: this module's templates (the manifest declares the provider).
        services.AddScoped<soft.square.net.WebApi.Contracts.Packs.IConfigurationPackContributor,
            soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Packs.DesignPackContributor>();
        services.AddScoped<DesignRevisionRetention>(); // drops old design revisions after each change
        services.AddScoped<DesignEvents>(); // contentdesigner.design-published.v1, into the outbox

        services.AddMediatorSourceGen();
        return services;
    }
}
