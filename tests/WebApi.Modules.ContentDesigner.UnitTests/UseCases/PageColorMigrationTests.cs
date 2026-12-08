using System.Reflection;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary>The one-time migration of raw page colors to theme tokens (2026-12-08, Q4 (a)), with its report.</summary>
public class PageColorMigrationTests
{
    private static readonly DateTimeOffset Now = TestClock.Start;

    // Stored designs from before the change hold raw colors the model no longer accepts: set them as the database would.
    private static void Set(object entity, string property, object? value)
    {
        for (var type = entity.GetType(); type is not null; type = type.BaseType)
            if (type.GetProperty(property, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is { } p)
            {
                p.SetValue(entity, value);
                return;
            }
        throw new InvalidOperationException(property);
    }

    private static DesignViews Legacy() =>
        new(new ViewDesign([new("a", RegionKind.Section)],
            [new Placement("content:x", "a", Tokens: new Dictionary<string, string> { ["color"] = "#1a73e8", ["color-dark"] = "#8ab4f8" },
                Nodes: [new NodeOverride("caption", new Dictionary<string, string> { ["color"] = "#222222" })])]),
            ViewDesign.Inherit(ViewKind.Mobile), ViewDesign.Inherit(ViewKind.Mobile), ViewDesign.Inherit(ViewKind.Mobile));

    private sealed class World
    {
        public List<PostDesign> Designs { get; } = [];
        public List<DocumentTemplate> Documents { get; } = [];
        public IRepository<PostDesign> DesignRepo { get; } = Substitute.For<IRepository<PostDesign>>();
        public IRepository<DocumentTemplate> DocumentRepo { get; } = Substitute.For<IRepository<DocumentTemplate>>();
        public IAccessScopes Access { get; } = Substitute.For<IAccessScopes>();

        public World()
        {
            DesignRepo.ListAsync(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(Designs.ToList()));
            DocumentRepo.ListAsync(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(Documents.ToList()));
            Access.UserId.Returns("admin-1");

            var design = PostDesign.Create(7, "pub-7", "post.news", 2, DesignViews.Starter, null, "u1", Now);
            Set(design, "Id", 1);
            Set(design, "Draft", Legacy());
            Set(design, "Published", new PublishedDesign(1, Legacy(), 2, new Dictionary<string, int>(), new Dictionary<string, string>(), "u1", Now));
            Designs.Add(design);
            Designs.Add(PostDesign.Create(8, "pub-8", "post.news", 2, DesignViews.Starter, null, "u1", Now)); // nothing to move

            var template = DocumentTemplate.Create("Legacy", null, "post.news", 2, DesignViews.Starter, "u1", Now);
            Set(template, "Id", 5);
            Set(template, "Views", Legacy());
            Documents.Add(template);
        }

        public async Task<PageColorMigrationReport> MigrateAsync(bool dryRun = false) =>
            (await new MigratePageColorsHandler(DesignRepo, DocumentRepo, Access, new TestClock())
                .Handle(new MigratePageColorsCommand(dryRun), default)).Value;
    }

    [Fact]
    public async Task A_dry_run_reports_every_color_and_changes_nothing()
    {
        var world = new World();

        var report = await world.MigrateAsync(dryRun: true);

        report.DryRun.ShouldBeTrue();
        (report.Designs, report.DocumentTemplates).ShouldBe((1, 1));
        report.Moves.Count.ShouldBe(9); // three per owner: draft, published, template
        (report.Mapped, report.Kept, report.Dropped).ShouldBe((6, 0, 3));
        report.Moves.ShouldContain(m => m.Owner == ColorOwnerKind.DesignPublished && m.PostId == 7 && m.View == "mobile" && m.Node == null
            && m.Hex == "#1a73e8" && m.To == "accent" && m.CheckFieldStyles);
        report.Moves.ShouldContain(m => m.Owner == ColorOwnerKind.DocumentTemplate && m.OwnerId == 5 && m.Node == "caption" && m.To == "text" && !m.CheckFieldStyles);
        PageColors.Holds(world.Designs[0].Draft).ShouldBeTrue();
        await world.DesignRepo.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Fact]
    public async Task The_migration_moves_draft_published_and_templates_once()
    {
        var world = new World();

        var report = await world.MigrateAsync();

        report.Moves.Count.ShouldBe(9);
        var design = world.Designs[0];
        PageColors.Holds(design.Draft).ShouldBeFalse();
        PageColors.Holds(design.Published!.Views).ShouldBeFalse();
        design.Published.DesignVersion.ShouldBe(1); // the same publication, in theme colors
        design.Draft.Mobile.AllPlacements.Single().Tokens.ShouldBe(new Dictionary<string, string> { ["foreground"] = "accent" });
        PageColors.Holds(world.Documents[0].Views).ShouldBeFalse();
        await world.DesignRepo.Received(1).UpdateAsync(Arg.Any<PostDesign>(), Arg.Any<CancellationToken>());
        await world.DocumentRepo.Received(1).UpdateAsync(Arg.Any<DocumentTemplate>(), Arg.Any<CancellationToken>());

        (await world.MigrateAsync()).Moves.ShouldBeEmpty(); // idempotent
    }

    [Fact]
    public void Restoring_a_revision_with_raw_colors_maps_them()
    {
        var design = PostDesign.Create(7, "pub-7", "post.news", 2, DesignViews.Starter, null, "u1", Now);
        var revision = design.Recorded.First();
        Set(revision, "Views", Legacy());

        design.Restore(revision, "u1", Now);

        PageColors.Holds(design.Draft).ShouldBeFalse();
        design.Draft.Mobile.AllPlacements.Single().NodeOf("caption")!.Tokens!["foreground"].ShouldBe("text");
    }
}
