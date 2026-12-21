using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.SettingsAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Data.Config;

/// <summary>Column sizes shared by the mappings.</summary>
public static class DataSchemaConstants
{
    /// <summary>A user id (the token's <c>sub</c>).</summary>
    public const int UserIdLength = 128;
}

/// <summary>A value stored as JSON text: converted with System.Text.Json and compared by its JSON.</summary>
internal static class JsonColumn
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static PropertyBuilder<T> AsJson<T>(this PropertyBuilder<T> property) =>
        property.HasConversion(
            value => JsonSerializer.Serialize(value, Options),
            json => JsonSerializer.Deserialize<T>(json, Options)!,
            new ValueComparer<T>(
                (a, b) => JsonSerializer.Serialize(a, Options) == JsonSerializer.Serialize(b, Options),
                value => JsonSerializer.Serialize(value, Options).GetHashCode(),
                value => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Options), Options)!));

    /// <summary>
    /// <see cref="AsJson{T}"/> for views, migrated as they are read (<see cref="ViewsMigration"/>: schema 1 views read as
    /// schema 2). A design read is saved in the new schema only with its next change.
    /// </summary>
    public static PropertyBuilder<DesignViews> AsViewsJson(this PropertyBuilder<DesignViews> property) =>
        property.HasConversion(
            value => JsonSerializer.Serialize(value, Options),
            json => ViewsMigration.Migrate(JsonSerializer.Deserialize<DesignViews>(json, Options)!),
            new ValueComparer<DesignViews>(
                (a, b) => JsonSerializer.Serialize(a, Options) == JsonSerializer.Serialize(b, Options),
                value => JsonSerializer.Serialize(value, Options).GetHashCode(),
                value => JsonSerializer.Deserialize<DesignViews>(JsonSerializer.Serialize(value, Options), Options)!));

    /// <summary><see cref="AsJson{T}"/> for a published design, its views migrated as they are read.</summary>
    public static PropertyBuilder<PublishedDesign?> AsPublishedJson(this PropertyBuilder<PublishedDesign?> property) =>
        property.HasConversion(
            value => JsonSerializer.Serialize(value, Options),
            json => Migrated(JsonSerializer.Deserialize<PublishedDesign?>(json, Options)),
            new ValueComparer<PublishedDesign?>(
                (a, b) => JsonSerializer.Serialize(a, Options) == JsonSerializer.Serialize(b, Options),
                value => JsonSerializer.Serialize(value, Options).GetHashCode(),
                value => JsonSerializer.Deserialize<PublishedDesign?>(JsonSerializer.Serialize(value, Options), Options)));

    private static PublishedDesign? Migrated(PublishedDesign? published) =>
        published is null ? null : published with { Views = ViewsMigration.Migrate(published.Views) };
}

public sealed class PostDesignConfiguration : IEntityTypeConfiguration<PostDesign>
{
    public void Configure(EntityTypeBuilder<PostDesign> design)
    {
        design.ToTable("post_designs");
        design.HasIndex(d => new { d.TenantId, d.PostId }).IsUnique();
        design.HasIndex(d => new { d.TenantId, d.PublicId });
        design.HasIndex(d => new { d.TenantId, d.Kind });
        design.Property(d => d.PublicId).HasMaxLength(PostDesign.PublicIdMaxLength);
        design.Property(d => d.Kind).HasMaxLength(PostDesign.KindMaxLength);
        design.Property(d => d.Draft).AsViewsJson().HasColumnName("DraftJson");
        design.Property(d => d.Published).AsPublishedJson().HasColumnName("PublishedJson");
        design.Property(d => d.PublishedFields).AsJson().HasColumnName("PublishedFieldsJson");
        design.Property(d => d.PublishedDisplays).AsJson().HasColumnName("PublishedDisplaysJson");
        design.Property(d => d.CreatedBy).HasMaxLength(DataSchemaConstants.UserIdLength);
        design.Property(d => d.UpdatedBy).HasMaxLength(DataSchemaConstants.UserIdLength);
        design.Property(d => d.Version).IsConcurrencyToken();
        // The revisions a change records are saved with it; the history is never loaded with the design.
        design.HasMany(d => d.Recorded).WithOne().HasForeignKey(r => r.PostDesignId).OnDelete(DeleteBehavior.Cascade);
        design.Navigation(d => d.Recorded).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

public sealed class PostDesignRevisionConfiguration : IEntityTypeConfiguration<PostDesignRevision>
{
    public void Configure(EntityTypeBuilder<PostDesignRevision> revision)
    {
        revision.ToTable("post_design_revisions");
        // Not unique: the number comes from the design's RevisionCount, guarded by its concurrency token, so a lost race
        // is the design's 409 (a unique index would fail first, as a plain database error).
        revision.HasIndex(r => new { r.TenantId, r.PostDesignId, r.Number });
        revision.HasIndex(r => new { r.TenantId, r.PostId, r.Number });
        revision.Property(r => r.Kind).HasMaxLength(PostDesignRevision.KindMaxLength);
        revision.Property(r => r.Views).AsViewsJson().HasColumnName("ViewsJson");
        revision.Property(r => r.By).HasMaxLength(DataSchemaConstants.UserIdLength);
    }
}

public sealed class DocumentTemplateConfiguration : IEntityTypeConfiguration<DocumentTemplate>
{
    public void Configure(EntityTypeBuilder<DocumentTemplate> template)
    {
        template.ToTable("document_templates");
        template.HasIndex(t => new { t.TenantId, t.Kind });
        template.Property(t => t.Name).HasMaxLength(DocumentTemplate.NameMaxLength);
        template.Property(t => t.Description).HasMaxLength(DocumentTemplate.DescriptionMaxLength);
        // The library's texts are Arabic first: Unicode columns on every engine (nvarchar, nvarchar2, text, utf8mb4).
        template.Property(t => t.NameAr).HasMaxLength(DocumentTemplate.NameMaxLength).IsUnicode();
        template.Property(t => t.DescriptionAr).HasMaxLength(DocumentTemplate.DescriptionMaxLength).IsUnicode();
        template.Property(t => t.TagList).HasMaxLength(DocumentTemplate.TagListMaxLength).IsUnicode();
        template.Property(t => t.PreviewAssetId).HasMaxLength(DocumentTemplate.PreviewAssetIdMaxLength);
        template.Ignore(t => t.Tags);
        template.Ignore(t => t.Titles);
        template.Ignore(t => t.Descriptions);
        template.OwnsMany(t => t.TagRows, tags =>
        {
            tags.ToTable("document_template_tags");
            tags.WithOwner().HasForeignKey("DocumentTemplateId");
            tags.HasKey(t => t.Id);
            tags.Property(t => t.Tag).HasMaxLength(DocumentTemplate.TagMaxLength).IsUnicode();
            tags.HasIndex("DocumentTemplateId", nameof(DocumentTemplateTag.Tag)).IsUnique();
            tags.HasIndex(t => t.Tag);
        });
        template.Navigation(t => t.TagRows).HasField("_tagRows").UsePropertyAccessMode(PropertyAccessMode.Field);
        template.Property(t => t.Kind).HasMaxLength(PostDesign.KindMaxLength);
        template.Property(t => t.Views).AsViewsJson().HasColumnName("ViewsJson");
        template.Property(t => t.CreatedBy).HasMaxLength(DataSchemaConstants.UserIdLength);
        template.Property(t => t.Version).IsConcurrencyToken();
    }
}

public sealed class BlockTemplateConfiguration : IEntityTypeConfiguration<BlockTemplate>
{
    public void Configure(EntityTypeBuilder<BlockTemplate> template)
    {
        template.ToTable("block_templates");
        template.HasIndex(t => new { t.TenantId, t.FieldKey, t.View });
        template.Property(t => t.Name).HasMaxLength(BlockTemplate.NameMaxLength);
        template.Property(t => t.FieldKey).HasMaxLength(BlockTemplate.FieldKeyMaxLength);
        template.Property(t => t.View).HasConversion<string>().HasMaxLength(16);
        template.Property(t => t.PartOrder).AsJson().HasColumnName("PartOrderJson").HasMaxLength(4000);
        template.Property(t => t.HiddenParts).AsJson().HasColumnName("HiddenPartsJson").HasMaxLength(4000);
        template.Property(t => t.Tokens).AsJson().HasColumnName("TokensJson").HasMaxLength(2000);
        template.Property(t => t.MigratedTo).HasMaxLength(BlockTemplate.MigratedToMaxLength);
        template.Property(t => t.CreatedBy).HasMaxLength(DataSchemaConstants.UserIdLength);
        template.Property(t => t.Version).IsConcurrencyToken();
    }
}

public sealed class StudioSettingsConfiguration : IEntityTypeConfiguration<StudioSettings>
{
    public void Configure(EntityTypeBuilder<StudioSettings> settings)
    {
        settings.ToTable("studio_settings");
        settings.HasIndex(s => s.TenantId).IsUnique();
        settings.Property(s => s.NewStudio).HasMaxLength(16);
        settings.Property(s => s.UpdatedBy).HasMaxLength(DataSchemaConstants.UserIdLength);
    }
}

public sealed class StudioLayoutDefaultConfiguration : IEntityTypeConfiguration<StudioLayoutDefault>
{
    public void Configure(EntityTypeBuilder<StudioLayoutDefault> defaults)
    {
        defaults.ToTable("studio_layout_defaults");
        defaults.HasIndex(d => new { d.TenantId, d.Workspace }).IsUnique();
        defaults.Property(d => d.Workspace).HasMaxLength(16);
        defaults.Property(d => d.Hidden).HasMaxLength(2000);
        defaults.Property(d => d.UpdatedBy).HasMaxLength(DataSchemaConstants.UserIdLength);
    }
}
