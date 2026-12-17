using System.Reflection;
using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.SettingsAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Data;

/// <summary>
/// The module's tenant data: schema "contentdesigner" in each tenant's database (table prefix on engines without schemas):
/// post designs and their revisions, document templates and block templates. Views are stored as JSON, one column per state, so the
/// aggregates' rules guard them and every engine stores them alike.
/// The platform's <see cref="TenantDbContext"/> adds the tenant filter on every <c>ITenantOwned</c> entity, stamps the
/// tenant on save and dispatches domain events. The entity mappings are the <c>IEntityTypeConfiguration</c> classes in
/// <c>Data/Config</c>; the migrations, one set per engine, are in <c>Data/Migrations/&lt;Provider&gt;</c>.
/// </summary>
public sealed class ContentDesignerDbContext(DbContextOptions<ContentDesignerDbContext> options, ITenantContext tenant) : TenantDbContext(options, tenant)
{
    protected override string Schema => "contentdesigner";

    /// <summary>The outbox (and inbox) tables, for <c>contentdesigner.design-published.v1</c>.</summary>
    protected override bool UsesIntegrationEvents => true;

    public DbSet<PostDesign> PostDesigns => Set<PostDesign>();
    public DbSet<PostDesignRevision> PostDesignRevisions => Set<PostDesignRevision>();
    public DbSet<DocumentTemplate> DocumentTemplates => Set<DocumentTemplate>();
    public DbSet<BlockTemplate> BlockTemplates => Set<BlockTemplate>();
    public DbSet<StudioSettings> StudioSettings => Set<StudioSettings>();
    public DbSet<StudioLayoutDefault> StudioLayoutDefaults => Set<StudioLayoutDefault>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());

        if (Database.ProviderName == "Oracle.EntityFrameworkCore")
        {
            // Oracle maps an unbounded string to NVARCHAR2(2000), and the module's JSON is often far longer: every JSON
            // column without a length is NCLOB there, a new one too. Oracle cannot compare, sort, group or DISTINCT an
            // NCLOB, so no query may do that with one of these.
            modelBuilder.Entity<PostDesign>().Property(d => d.Draft).HasColumnType("NCLOB");
            modelBuilder.Entity<PostDesign>().Property(d => d.Published).HasColumnType("NCLOB");
            modelBuilder.Entity<PostDesign>().Property(d => d.PublishedFields).HasColumnType("NCLOB");
            modelBuilder.Entity<PostDesignRevision>().Property(r => r.Views).HasColumnType("NCLOB");
            modelBuilder.Entity<DocumentTemplate>().Property(t => t.Views).HasColumnType("NCLOB");
            modelBuilder.Entity<BlockTemplate>().Property(t => t.ContentJson).HasColumnType("NCLOB");
            modelBuilder.Entity<BlockTemplate>().Property(t => t.MigrationJson).HasColumnType("NCLOB");
            modelBuilder.Entity<StudioLayoutDefault>().Property(d => d.Layout).HasColumnType("NCLOB");
        }
    }
}
