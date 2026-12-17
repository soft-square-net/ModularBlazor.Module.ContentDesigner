using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Data;
using soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Http;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure;

public static class InfrastructureServiceExtensions
{
    /// <summary>
    /// The module's infrastructure, in the module's own container (it unloads with the module):
    /// <list type="bullet">
    /// <item>the tenant DbContext, and through it <c>IRepository&lt;T&gt;</c> / <c>IReadRepository&lt;T&gt;</c> for every
    /// aggregate root (PostDesign, PostDesignRevision, DocumentTemplate, BlockTemplate);</item>
    /// <item>the integration outbox of that context (the module publishes events and subscribes to none);</item>
    /// <item>the HTTP clients of Content, DynamicFields, Organization and NewsRoom (optional), through the gateway;</item>
    /// <item>the module's memory cache (field versions, rendered pages), size-limited.</item>
    /// </list>
    /// </summary>
    public static IServiceCollection AddInfrastructureServices(this IServiceCollection services)
    {
        // A new tenant gets the new studio «on» (existing ones have it off): detected before the migrations run, written after.
        services.AddSingleton<FreshTenants>();
        services.AddSingleton<ITenantInitializer, DetectFreshTenant>();
        services.AddTenantDbContext<ContentDesignerDbContext>();
        services.AddSingleton<ITenantInitializer, SeedStudioDefaults>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddIntegrationEvents<ContentDesignerDbContext>(o => o.Source = "contentdesigner"); // the outbox

        services.AddHttpContextAccessor();
        services.AddSingleton<IMemoryCache>(_ => new MemoryCache(new MemoryCacheOptions { SizeLimit = 64 * 1024 * 1024 }));
        services.AddHttpClient(nameof(ServiceTokenSource), client => client.Timeout = TimeSpan.FromSeconds(10));
        services.AddSingleton<ServiceTokenSource>();
        services.AddHttpClient<Gateway>(client => client.Timeout = TimeSpan.FromSeconds(15));
        services.AddScoped<IContentApi, ContentApi>();
        services.AddScoped<IFieldsApi, FieldsApi>();
        services.AddScoped<IDisplaysApi, DisplaysApi>();
        services.AddScoped<ITransferTransaction, TransferTransaction>();
        services.AddScoped<IPublishedFieldsStore, PublishedFieldsStore>();
        services.AddScoped<INewsRoomApi, NewsRoomApi>();
        services.AddScoped<ITermsApi, TermsApi>();
        services.AddScoped<IBrandingApi, BrandingApi>();
        // A file's public address, asked as a reader who is not signed in, without following Storage's redirect.
        services.AddHttpClient(PublicAssetsApi.ClientName, client => client.Timeout = TimeSpan.FromSeconds(5))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddScoped<IPublicAssetsApi, PublicAssetsApi>();
        services.AddHttpClient(OrganizationApi.ClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
        services.AddScoped<IOrganizationApi, OrganizationApi>();
        return services;
    }
}
