using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.SettingsAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Data;

namespace soft.square.net.WebApi.Modules.ContentDesigner.MigrationTests;

/// <summary>
/// One engine's migration set against a real database of that engine in Docker:
/// <list type="number">
/// <item>its model snapshot matches the model (no pending model changes; no database needed);</item>
/// <item>every migration applies to an empty database, in order;</item>
/// <item>the data step of <c>PostKindsAsFieldKeys</c> works both ways: down to the enum names, up to the field keys, in
/// the designs and the document templates, leaving a kind that never was an enum name alone;</item>
/// <item>the template library's columns (<c>TemplateLibrary</c>) keep Arabic text and tags, with their tag rows;</item>
/// <item>the field versions kept with a published design (<c>PublishedFieldVersions</c>) fit, however long;</item>
/// <item>so do the module's other JSON columns: drafts, published designs, revisions, templates, block contents and
/// migration records, dock layouts. On Oracle, the migration that made them NCLOB (<c>OracleLongJson</c>) keeps their
/// rows both ways, and does not go back over a value that no longer fits;</item>
/// <item>every migration's Down runs (down to an empty schema), and every Up again.</item>
/// </list>
/// Without Docker the database tests are skipped.
/// </summary>
public abstract class MigrationHarness
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 9, 0, 0, TimeSpan.Zero);

    /// <summary>The migration that turns the kinds into field keys (its id ends with this name on every engine).</summary>
    private const string KindsMigration = "_PostKindsAsFieldKeys";

    /// <summary>The migration that makes the JSON columns NCLOB (Oracle only).</summary>
    private const string LongJsonMigration = "_OracleLongJson";

    protected abstract DatabaseProvider Provider { get; }

    /// <summary>The engine's container (not started).</summary>
    protected abstract IDatabaseContainer CreateContainer();

    /// <summary>A connection string that is never opened (the model check needs none).</summary>
    protected abstract string OfflineConnection { get; }

    /// <summary>A table of the module (<c>post_designs</c>), quoted, with its schema or prefix.</summary>
    protected abstract string Table(string name);

    /// <summary>A column or alias, quoted.</summary>
    protected abstract string Column(string name);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void TheModelSnapshotMatchesTheModel()
    {
        using var context = Context(OfflineConnection);

        context.Database.HasPendingModelChanges().ShouldBeFalse($"{Provider}: the model has changes no migration has: add one.");
    }

    [Fact]
    public async Task AppliesEveryMigrationAndMapsTheKindsBothWays()
    {
        await using var container = await StartAsync();
        var connection = container.GetConnectionString();

        // 1. Every migration, from an empty database.
        await using (var context = Context(connection))
        {
            var all = context.Database.GetMigrations().ToList();
            all.Count.ShouldBeGreaterThan(1);
            await context.Database.MigrateAsync(Ct);
            (await context.Database.GetAppliedMigrationsAsync(Ct)).ShouldBe(all);
            (await context.Database.GetPendingMigrationsAsync(Ct)).ShouldBeEmpty();
        }

        // 2. A design, and templates of the six built-in kinds and of one an editor added since.
        string[] kinds = ["post.article", "post.news", "post.video", "post.reportage", "post.photo-story", "post.other", "post.opinion"];
        await using (var context = Context(connection))
        {
            context.PostDesigns.Add(PostDesign.Create(7, "pub-7", "post.photo-story", 1, DesignViews.Starter, null, "desk", Now));
            foreach (var kind in kinds)
                context.DocumentTemplates.Add(DocumentTemplate.Create("Template of " + kind, null, kind, 1, DesignViews.Starter, "desk", Now));
            await context.SaveChangesAsync(Ct);
        }

        // 3. Down to the enum names (the step before the kinds migration).
        await using (var context = Context(connection))
        {
            var all = context.Database.GetMigrations().ToList();
            var step = all.FindIndex(m => m.EndsWith(KindsMigration, StringComparison.Ordinal));
            step.ShouldBeGreaterThan(0, "the kinds migration exists");
            await context.GetService<IMigrator>().MigrateAsync(all[step - 1], Ct);
        }
        await using (var context = Context(connection))
        {
            (await Kinds(context, "post_designs")).ShouldBe(["PhotoStory"]);
            (await Kinds(context, "document_templates")).ShouldBe(
                ["Article", "News", "Video", "Reportage", "PhotoStory", "Other", "post.opinion"], ignoreOrder: true);
        }

        // 4. Up again: the enum names become field keys, and the rows read through EF.
        await using (var context = Context(connection))
        {
            await context.Database.MigrateAsync(Ct);
            (await Kinds(context, "post_designs")).ShouldBe(["post.photo-story"]);
            (await Kinds(context, "document_templates")).ShouldBe(kinds, ignoreOrder: true);
            (await context.PostDesigns.AsNoTracking().SingleAsync(Ct)).Kind.ShouldBe("post.photo-story");
            (await context.DocumentTemplates.AsNoTracking().CountAsync(Ct)).ShouldBe(kinds.Length);
        }

        // 4b. The template library's columns (TemplateLibrary): Arabic text and tags round-trip on every engine, the tag
        //     rows follow the template, and the lookups' queries run on the engine's SQL.
        const string arabicName = "قراءة طويلة مُشَكَّلة";
        const string arabicDescription = "صفحة هادئة للقراءة، بلا إعلانات.";
        await using (var context = Context(connection))
        {
            var template = await context.DocumentTemplates.FirstAsync(t => t.Kind == "post.news", Ct);
            template.Describe(arabicName, arabicDescription, ["تحقيق", "long-read"], Guid.NewGuid().ToString(), Now);
            await context.SaveChangesAsync(Ct);
        }
        await using (var context = Context(connection))
        {
            var template = await context.DocumentTemplates.AsNoTracking().SingleAsync(t => t.Kind == "post.news", Ct);
            template.NameAr.ShouldBe(arabicName);
            template.DescriptionAr.ShouldBe(arabicDescription);
            template.Tags.ShouldBe(["تحقيق", "long-read"]);
            template.TagRows.Select(r => r.Tag).ShouldBe(["تحقيق", "long-read"], ignoreOrder: true);
            (await context.DocumentTemplates.AsNoTracking().CountAsync(t => t.TagList!.Contains("|تحقيق|"), Ct)).ShouldBe(1);
            var tags = await context.DocumentTemplates.AsNoTracking().SelectMany(t => t.TagRows).GroupBy(r => r.Tag)
                .Select(g => new { Tag = g.Key, Count = g.Count() }).OrderBy(g => g.Tag).ToListAsync(Ct);
            tags.Select(t => t.Tag).ShouldBe(["long-read", "تحقيق"], ignoreOrder: true);
        }

        // 4c. The field versions (PublishedFieldVersions) and displays (PublishedDisplays) kept with a published design are
        //     the definitions of a whole kind and whole display trees:
        //     far past the 2000 characters Oracle gives a string column by default.
        var title = new string('x', 20_000) + " حقل";
        var kept = System.Text.Json.JsonSerializer.SerializeToElement(new { key = "post.photo-story", version = 1, title });
        await using (var context = Context(connection))
        {
            var design = await context.PostDesigns.SingleAsync(Ct);
            design.PublishedFields.ShouldBeNull();
            design.PublishedDisplays.ShouldBeNull();
            design.Publish(new Dictionary<string, int>(), new Dictionary<string, string>(), "desk", Now, [kept], [new("block.image", "wide", [1], kept)]);
            await context.SaveChangesAsync(Ct);
        }
        await using (var context = Context(connection))
        {
            var design = await context.PostDesigns.AsNoTracking().SingleAsync(Ct);
            design.PublishedFields.ShouldHaveSingleItem().GetProperty("title").GetString().ShouldBe(title);
            design.PublishedDisplays.ShouldHaveSingleItem().Display.GetProperty("title").GetString().ShouldBe(title);
            // The backfill's batch query: a null test on the published design's JSON column, on every provider.
            (await context.PostDesigns.AsNoTracking().Where(d => d.Published != null && d.Id > 0).OrderBy(d => d.Id).Take(100).ToListAsync(Ct))
                .ShouldHaveSingleItem().Id.ShouldBe(design.Id);
            (await context.PostDesigns.AsNoTracking().Where(d => d.Published != null && d.Id > design.Id).OrderBy(d => d.Id).Take(100).ToListAsync(Ct))
                .ShouldBeEmpty();
        }

        // 4d. Views, a block template's content and migration record and a dock layout are far longer than the 2000
        //     characters Oracle gives a string column by default: every one of them saves and reads back whole.
        await LongJsonFits(connection);

        // 4e. On Oracle those columns are NCLOB through a migration of their own (OracleLongJson). Leaves values that fit
        //     the old columns, for the Downs of step 5.
        if (Provider == DatabaseProvider.Oracle)
            await LongJsonKeepsItsRowsBothWays(connection);

        // 5. Every Down, then every Up again.
        await using (var context = Context(connection))
        {
            await context.GetService<IMigrator>().MigrateAsync(Migration.InitialDatabase, Ct);
            (await context.Database.GetAppliedMigrationsAsync(Ct)).ShouldBeEmpty();
            await context.Database.MigrateAsync(Ct);
            (await context.Database.GetPendingMigrationsAsync(Ct)).ShouldBeEmpty();
        }
    }

    /// <summary>
    /// Writes a value over 2000 characters into each JSON column, the way the module writes it and each in a save of its
    /// own, so a failure names every column that refuses it; then reads them all back.
    /// </summary>
    private async Task LongJsonFits(string connection)
    {
        // From an ordinary page (about 5,000 characters) to a large one (about 50,000).
        var draft = ViewsWith(30);
        var revised = ViewsWith(120);
        var published = ViewsWith(340);
        var made = ViewsWith(60);
        var content = JsonWith("\"field\":\"block.text\",\"text\":\"نص طويل 📰\"", 60_000);
        var changes = JsonWith("\"display\":\"card\"", 200_000);
        var layout = JsonWith("\"title\":\"اللوحة\"", 12_000);

        int designId, shortBlockId;
        await using (var context = Context(connection))
        {
            var design = PostDesign.Create(8001, "pub-8001", "post.news", 1, DesignViews.Starter, null, "desk", Now);
            design.Publish(new Dictionary<string, int>(), new Dictionary<string, string>(), "desk", Now);
            var block = BlockTemplate.Create("Short", "block.text", ViewKind.Mobile, null, null, null, null, "desk", Now);
            context.AddRange(design, block);
            await context.SaveChangesAsync(Ct);
            (designId, shortBlockId) = (design.Id, block.Id);
        }

        var refused = new List<string>();
        async Task Save(string what, Func<ContentDesignerDbContext, Task> change)
        {
            await using var context = Context(connection);
            await change(context);
            try
            {
                await context.SaveChangesAsync(Ct);
            }
            catch (DbUpdateException e)
            {
                refused.Add($"{what}: {e.GetBaseException().Message.ReplaceLineEndings(" ")}");
            }
        }

        await Save("post_designs.DraftJson (a draft)", async context =>
        {
            var design = await context.PostDesigns.SingleAsync(d => d.Id == designId, Ct);
            context.Entry(design).Property(d => d.Draft).CurrentValue = draft;
        });
        await Save("post_designs.PublishedJson (a published design)", async context =>
        {
            var design = await context.PostDesigns.SingleAsync(d => d.Id == designId, Ct);
            context.Entry(design).Property(d => d.Published).CurrentValue = design.Published! with { Views = published };
        });
        await Save("post_design_revisions.ViewsJson (a revision)", async context =>
        {
            var revision = await context.PostDesignRevisions.FirstAsync(r => r.PostDesignId == designId && r.Number == 1, Ct);
            context.Entry(revision).Property(r => r.Views).CurrentValue = revised;
        });
        await Save("document_templates.ViewsJson (a template)", context =>
        {
            context.DocumentTemplates.Add(DocumentTemplate.Create("Long template", null, "post.longread", 1, made, "desk", Now));
            return Task.CompletedTask;
        });
        await Save("block_templates.ContentJson (a block template's content)", context =>
        {
            context.BlockTemplates.Add(BlockTemplate.Create("Long", "block.text", ViewKind.Mobile, null, null, null, content, "desk", Now));
            return Task.CompletedTask;
        });
        await Save("block_templates.MigrationJson (a block template's migration record)", async context =>
        {
            var block = await context.BlockTemplates.SingleAsync(t => t.Id == shortBlockId, Ct);
            block.Migrate("display:card", changes, Now);
        });
        await Save("studio_layout_defaults.Layout (a dock layout)", context =>
        {
            context.StudioLayoutDefaults.Add(StudioLayoutDefault.Create(StudioLayoutWorkspaces.Editor, layout, null, "desk", Now));
            return Task.CompletedTask;
        });

        refused.ShouldBeEmpty($"{Provider} refused:{Environment.NewLine}{string.Join(Environment.NewLine, refused)}");

        await using (var context = Context(connection))
        {
            var design = await context.PostDesigns.AsNoTracking().SingleAsync(d => d.Id == designId, Ct);
            PostDesign.Same(design.Draft, draft).ShouldBeTrue("the draft reads back whole");
            PostDesign.Same(design.Published!.Views, published).ShouldBeTrue("the published design reads back whole");
            var revision = await context.PostDesignRevisions.AsNoTracking().SingleAsync(r => r.PostDesignId == designId && r.Number == 1, Ct);
            PostDesign.Same(revision.Views, revised).ShouldBeTrue("the revision reads back whole");
            var template = await context.DocumentTemplates.AsNoTracking().SingleAsync(t => t.Kind == "post.longread", Ct);
            PostDesign.Same(template.Views, made).ShouldBeTrue("the template reads back whole");
            (await context.BlockTemplates.AsNoTracking().SingleAsync(t => t.Name == "Long", Ct)).ContentJson.ShouldBe(content);
            (await context.BlockTemplates.AsNoTracking().SingleAsync(t => t.Id == shortBlockId, Ct)).MigrationJson.ShouldBe(changes);
            (await context.StudioLayoutDefaults.AsNoTracking().SingleAsync(Ct)).Layout.ShouldBe(layout);
        }

        // A new design and a publication insert the design's JSON and its revision's in one save: that batch works too.
        await using (var context = Context(connection))
        {
            var design = PostDesign.Create(8002, "pub-8002", "post.news", 1, draft, null, "desk", Now);
            context.PostDesigns.Add(design);
            await context.SaveChangesAsync(Ct);
            design.Publish(new Dictionary<string, int>(), new Dictionary<string, string>(), "desk", Now);
            await context.SaveChangesAsync(Ct);
            designId = design.Id;
        }
        await using (var context = Context(connection))
        {
            var design = await context.PostDesigns.AsNoTracking().SingleAsync(d => d.Id == designId, Ct);
            PostDesign.Same(design.Published!.Views, draft).ShouldBeTrue("a long design publishes");
            var revisions = await context.PostDesignRevisions.AsNoTracking().Where(r => r.PostDesignId == designId).ToListAsync(Ct);
            revisions.Count.ShouldBe(2);
            revisions.ShouldAllBe(r => PostDesign.Same(r.Views, draft));
        }
    }

    /// <summary>
    /// <c>OracleLongJson</c> rebuilds its columns, on the rows <see cref="LongJsonFits"/> left: Down is refused while a value
    /// would have to be cut and changes nothing; once the values fit, they come through Down and through Up unchanged.
    /// </summary>
    private async Task LongJsonKeepsItsRowsBothWays(string connection)
    {
        (string Table, string Column, bool Required)[] columns =
        [
            ("post_designs", "DraftJson", true),
            ("post_designs", "PublishedJson", false),
            ("post_design_revisions", "ViewsJson", true),
            ("document_templates", "ViewsJson", true),
            ("block_templates", "ContentJson", false),
            ("block_templates", "MigrationJson", false),
            ("studio_layout_defaults", "Layout", false),
        ];

        string previous;
        List<string> later;
        await using (var context = Context(connection))
        {
            var all = context.Database.GetMigrations().ToList();
            var step = all.FindIndex(m => m.EndsWith(LongJsonMigration, StringComparison.Ordinal));
            step.ShouldBeGreaterThan(0, "the NCLOB migration exists");
            previous = all[step - 1];
            later = all[(step + 1)..];
        }

        async Task MigrateTo(string? migration)
        {
            await using var context = Context(connection);
            await context.GetService<IMigrator>().MigrateAsync(migration, Ct);
        }

        async Task<string> Refusal()
        {
            var e = await Should.ThrowAsync<Exception>(() => MigrateTo(previous));
            var message = e.GetBaseException().Message;
            message.ShouldContain("ORA-20000");
            return message;
        }

        // Read past EF: each column as the dictionary has it, and every value in it.
        async Task<List<string>> Read(Func<(string Table, string Column, bool Required), string> query)
        {
            await using var context = Context(connection);
            await context.Database.OpenConnectionAsync(Ct);
            var lines = new List<string>();
            foreach (var column in columns)
            {
                await using var command = context.Database.GetDbConnection().CreateCommand();
                command.CommandText = query(column);
                await using var reader = await command.ExecuteReaderAsync(Ct);
                while (await reader.ReadAsync(Ct))
                    lines.Add($"{column.Table}.{column.Column} {reader.GetValue(0)}: {(reader.IsDBNull(1) ? "NULL" : reader.GetString(1))}");
            }
            return lines;
        }
        Task<List<string>> Values() => Read(c => $"SELECT {Column("Id")}, {Column(c.Column)} FROM {Table(c.Table)} ORDER BY {Column("Id")}");
        Task<List<string>> Types() => Read(c =>
            "SELECT 'is', CASE DATA_TYPE WHEN 'NVARCHAR2' THEN DATA_TYPE || '(' || CHAR_LENGTH || ')' ELSE DATA_TYPE END " +
            "|| CASE NULLABLE WHEN 'N' THEN ' NOT NULL' ELSE '' END FROM USER_TAB_COLUMNS " +
            $"WHERE TABLE_NAME = 'contentdesigner_{c.Table}' AND COLUMN_NAME = '{c.Column}'");
        List<string> All(string type) => [.. columns.Select(c => $"{c.Table}.{c.Column} is: {type}{(c.Required ? " NOT NULL" : "")}")];

        (await Types()).ShouldBe(All("NCLOB"));

        // Every column holds a long value now: each is named, and not a column or a value has moved.
        var whole = await Values();
        var refused = await Refusal();
        foreach (var (table, column, _) in columns)
            refused.ShouldContain($"contentdesigner_{table}.{column} (rows: ");
        (await Types()).ShouldBe(All("NCLOB"));
        (await Values()).ShouldBe(whole);
        // It is still applied; the migrations after it were undone on the way to it, and come back.
        await using (var context = Context(connection))
            (await context.Database.GetPendingMigrationsAsync(Ct)).ShouldBe(later);
        await MigrateTo(null);
        await using (var context = Context(connection))
            (await context.Database.GetPendingMigrationsAsync(Ct)).ShouldBeEmpty();

        // Values that fit: Arabic, one of exactly 2000 characters, and a NULL in every column that takes one.
        var full = "{\"field\":\"block.text\",\"text\":\"نص قديم 📰\",\"filler\":\"";
        full += new string('ض', 2000 - full.Length - 2) + "\"}";
        const string record = "{\"display\":\"بطاقة\"}";
        const string layout = "{\"title\":\"لوحة المحرر 🗞\"}";
        await using (var context = Context(connection))
        {
            await context.PostDesigns.ExecuteUpdateAsync(s => s.SetProperty(d => d.Draft, DesignViews.Starter), Ct);
            await context.PostDesignRevisions.ExecuteUpdateAsync(s => s.SetProperty(r => r.Views, DesignViews.Starter), Ct);
            await context.DocumentTemplates.ExecuteUpdateAsync(s => s.SetProperty(t => t.Views, DesignViews.Starter), Ct);
            await context.BlockTemplates.Where(t => t.ContentJson != null).ExecuteUpdateAsync(s => s.SetProperty(t => t.ContentJson, full), Ct);
            await context.BlockTemplates.Where(t => t.MigrationJson != null).ExecuteUpdateAsync(s => s.SetProperty(t => t.MigrationJson, record), Ct);
            await context.StudioLayoutDefaults.ExecuteUpdateAsync(s => s.SetProperty(d => d.Layout, layout), Ct);

            var published = await context.PostDesigns.SingleAsync(d => d.PostId == 8001, Ct);
            published.Publish(new Dictionary<string, int>(), new Dictionary<string, string>(), "desk", Now);
            (await context.PostDesigns.SingleAsync(d => d.PostId == 8002, Ct)).Unpublish("desk", Now);
            context.StudioLayoutDefaults.Add(StudioLayoutDefault.Create(StudioLayoutWorkspaces.Writer, null, ["ai"], "desk", Now));
            await context.SaveChangesAsync(Ct);
        }

        var rows = await Values();
        foreach (var (table, column, required) in columns)
        {
            var values = rows.Where(r => r.StartsWith($"{table}.{column} ", StringComparison.Ordinal)).ToList();
            values.ShouldContain(r => !r.EndsWith(": NULL", StringComparison.Ordinal), $"{table}.{column} has a value to keep");
            if (!required) values.ShouldContain(r => r.EndsWith(": NULL", StringComparison.Ordinal), $"{table}.{column} has a NULL to keep");
        }
        rows.ShouldContain(r => r.EndsWith(full, StringComparison.Ordinal));

        await MigrateTo(previous);
        (await Types()).ShouldBe(All("NVARCHAR2(2000)"));
        (await Values()).ShouldBe(rows);

        await MigrateTo(null);
        (await Types()).ShouldBe(All("NCLOB"));
        (await Values()).ShouldBe(rows);

        // One character more is one too many.
        await using (var context = Context(connection))
            await context.BlockTemplates.Where(t => t.ContentJson != null).ExecuteUpdateAsync(s => s.SetProperty(t => t.ContentJson, full + " "), Ct);
        (await Refusal()).ShouldContain("contentdesigner_block_templates.ContentJson (rows: 1)");
        await using (var context = Context(connection))
            await context.BlockTemplates.Where(t => t.ContentJson != null).ExecuteUpdateAsync(s => s.SetProperty(t => t.ContentJson, full), Ct);
        await MigrateTo(null);
    }

    /// <summary>Views that place <paramref name="parts"/> values on Mobile: over 100 characters of JSON each.</summary>
    private static DesignViews ViewsWith(int parts)
    {
        var mobile = DesignViews.Starter.Mobile with
        {
            Placements = [.. Enumerable.Range(0, parts).Select(i => new Placement($"prop:field-{i}", "main", i))]
        };
        return DesignViews.Starter.With(ViewKind.Mobile, mobile).Checked();
    }

    /// <summary>A JSON object holding <paramref name="members"/> and a filler of <paramref name="filler"/> characters.</summary>
    private static string JsonWith(string members, int filler) =>
        "{" + members + ",\"filler\":\"" + new string('x', filler) + "\"}";

    /// <summary>The kinds of every row of a table.</summary>
    private async Task<List<string>> Kinds(ContentDesignerDbContext context, string table)
    {
        var sql = $"SELECT {Column("Kind")} AS {Column("Value")} FROM {Table(table)}"; // names only, from this class
        return await context.Database.SqlQueryRaw<string>(sql).ToListAsync(Ct);
    }

    private async Task<IDatabaseContainer> StartAsync()
    {
        IDatabaseContainer container;
        try
        {
            container = CreateContainer();
            await container.StartAsync(Ct);
        }
        catch (Exception e) when (e is DockerUnavailableException || e.InnerException is DockerUnavailableException)
        {
            Assert.Skip($"{Provider}: Docker is not available ({e.Message}).");
            throw; // not reached
        }
        return container;
    }

    /// <summary>A context on <paramref name="connection"/> with this engine's migration set, as the platform builds it.</summary>
    private ContentDesignerDbContext Context(string connection)
    {
        var services = new ServiceCollection();
        services.AddScoped<DomainEventDispatcher>();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        var provider = services.BuildServiceProvider().CreateScope().ServiceProvider;

        var options = new DbContextOptionsBuilder<ContentDesignerDbContext>();
        DatabaseProviderAdapter.For(Provider).Use(options, connection, "contentdesigner_tests");
        options.ReplaceService<IMigrationsAssembly, ProviderMigrationsAssembly>();
        options.UseApplicationServiceProvider(provider);
        return new ContentDesignerDbContext(options.Options, new TestTenant("acme"));
    }

    private sealed class TestTenant(string id) : ITenantContext
    {
        public TenantInfo? Tenant { get; } = new(id, id, TenantStatus.Active, [], "", "contentdesigner_tests");
        public string? ResolvedBy => "test";
    }
}
