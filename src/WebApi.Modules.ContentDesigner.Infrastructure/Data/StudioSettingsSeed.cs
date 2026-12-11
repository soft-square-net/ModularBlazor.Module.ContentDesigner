using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.SettingsAggregate;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Data;

/// <summary>Tenants whose Content Designer database had no migration yet when the module met them: new tenants.</summary>
public sealed class FreshTenants
{
    private readonly ConcurrentDictionary<string, bool> _tenants = new(StringComparer.OrdinalIgnoreCase);

    public void Add(string tenantId) => _tenants[tenantId] = true;

    /// <summary>True once for a tenant that was added.</summary>
    public bool Take(string tenantId) => _tenants.TryRemove(tenantId, out _);
}

/// <summary>
/// Runs <b>before</b> the migrations (it is registered before the module's database): a tenant whose database holds no
/// migration yet is a new tenant, so <see cref="SeedStudioDefaults"/> gives it the new studio «on» (decision 2 of the new
/// studio layout plan: off for existing tenants, on for new ones). An existing tenant has no row, and so has it off.
/// </summary>
public sealed class DetectFreshTenant(IServiceProvider services, FreshTenants fresh) : ITenantInitializer
{
    public async Task InitializeAsync(TenantInfo tenant, CancellationToken ct)
    {
        await using var scope = services.CreateTenantScope(tenant);
        var db = scope.ServiceProvider.GetRequiredService<ContentDesignerDbContext>();
        if (!(await db.Database.GetAppliedMigrationsAsync(ct)).Any()) fresh.Add(tenant.Id);
    }
}

/// <summary>Runs <b>after</b> the migrations: writes the new tenant's setting (see <see cref="DetectFreshTenant"/>).</summary>
public sealed class SeedStudioDefaults(IServiceProvider services, FreshTenants fresh, TimeProvider clock) : ITenantInitializer
{
    public const string System = "system";

    public async Task InitializeAsync(TenantInfo tenant, CancellationToken ct)
    {
        if (!fresh.Take(tenant.Id)) return;
        await using var scope = services.CreateTenantScope(tenant);
        await WriteAsync(scope.ServiceProvider.GetRequiredService<ContentDesignerDbContext>(), clock, ct);
    }

    /// <summary>A new tenant's row: the new studio «on». Nothing when the tenant has one already.</summary>
    public static async Task WriteAsync(ContentDesignerDbContext db, TimeProvider clock, CancellationToken ct)
    {
        if (await db.StudioSettings.AnyAsync(ct)) return;
        db.StudioSettings.Add(StudioSettings.Create(NewStudioModes.On, System, clock.GetUtcNow()));
        await db.SaveChangesAsync(ct);
    }
}
