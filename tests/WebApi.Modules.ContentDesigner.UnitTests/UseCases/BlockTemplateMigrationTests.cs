using System.Reflection;
using System.Text.Json.Nodes;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Templates;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary>The one-time migration of block templates into display drafts or one placement's overrides (Displays D2).</summary>
public class BlockTemplateMigrationTests
{
    private static readonly DateTimeOffset Now = TestClock.Start;

    private static T WithId<T>(T entity, int id) where T : class
    {
        for (var type = typeof(T); type is not null; type = type.BaseType)
            if (type.GetProperty("Id", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is { } property)
            {
                property.SetValue(entity, id);
                return entity;
            }
        throw new InvalidOperationException("No Id.");
    }

    private static BlockTemplate Template(int id, string field, ViewKind view, IReadOnlyList<string>? order = null, IReadOnlyList<string>? hidden = null,
        params (string, string)[] tokens) =>
        WithId(BlockTemplate.Create($"Template {id}", field, view, order, hidden, Samples.Tokens(tokens), null, "editor-1", Now), id);

    // ───────────── the plan ─────────────

    [Fact]
    public void A_template_of_tokens_used_once_becomes_overrides_any_other_a_display()
    {
        var tokensOnly = Template(1, "block.heading", ViewKind.Mobile, tokens: ("align", "center"));
        var ordered = Template(2, "block.image", ViewKind.Mobile, ["alt"]);

        BlockTemplateMigrationPlan.ToOverrides(tokensOnly, 1).ShouldBeTrue();
        BlockTemplateMigrationPlan.ToOverrides(tokensOnly, 2).ShouldBeFalse();
        BlockTemplateMigrationPlan.ToOverrides(tokensOnly, 0).ShouldBeFalse();
        BlockTemplateMigrationPlan.ToOverrides(ordered, 1).ShouldBeFalse();
        BlockTemplateMigrationPlan.DisplayKeyOf(12).ShouldBe("template-12");
    }

    [Fact]
    public void The_placement_s_own_tokens_win_over_the_template_s()
    {
        var merged = BlockTemplateMigrationPlan.Merge(Samples.Tokens(("align", "center"), ("tone", "muted")), Samples.Tokens(("tone", "accent")))!;

        merged["align"].ShouldBe("center");
        merged["tone"].ShouldBe("accent");
        BlockTemplateMigrationPlan.Merge(StyleTokens.Empty, null).ShouldBeNull();
    }

    [Fact]
    public void The_tree_follows_the_part_order_leaves_out_hidden_parts_and_keeps_the_tokens()
    {
        var video = Template(3, "block.video", ViewKind.Desktop, ["thumbnail"], ["video"], ("width", "wide"));

        var tree = BlockTemplateMigrationPlan.Tree(video, Samples.Block("block.video"));

        tree["kind"]!.GetValue<string>().ShouldBe("stack");
        tree["tokens"]!["width"]!.GetValue<string>().ShouldBe("wide");
        var values = tree["children"]!.AsArray();
        values.Select(v => v!["property"]!.GetValue<string>()).ShouldBe(["thumbnail"]);
        values[0]!["as"]!.GetValue<string>().ShouldBe("image");
        values[0]!["kind"]!.GetValue<string>().ShouldBe("value");
    }

    [Fact]
    public void A_heading_shows_its_text_as_a_heading_and_unknown_parts_are_skipped()
    {
        var heading = Template(4, "block.heading", ViewKind.Mobile, ["gone", "text"]);

        var values = BlockTemplateMigrationPlan.Tree(heading, Samples.Block("block.heading"))["children"]!.AsArray();

        values.ShouldHaveSingleItem()!["as"]!.GetValue<string>().ShouldBe("heading");
        BlockTemplateMigrationPlan.Tree(heading, Samples.Block("block.heading")).ContainsKey("tokens").ShouldBeFalse();
    }

    [Fact]
    public void The_draft_holds_the_default_tree_and_the_template_s_view_as_a_device_tree()
    {
        var image = Template(2, "block.image", ViewKind.Tablet, ["alt", "image"]);

        var draft = BlockTemplateMigrationPlan.Draft(image, Samples.Block("block.image"));

        draft.Title["en"].ShouldBe("Template 2");
        draft.Fits.ShouldBeNull();
        draft.Trees.Select(t => t.Key).ShouldBe(["default", "tablet"], ignoreOrder: true);
        draft.Trees["tablet"]!["children"]!.AsArray().Select(v => v!["property"]!.GetValue<string>()).ShouldBe(["alt", "image"]);
    }

    // ───────────── the handlers ─────────────

    private sealed class World
    {
        public List<BlockTemplate> Templates { get; } = [];
        public List<PostDesign> Designs { get; } = [];
        public List<DocumentTemplate> Documents { get; } = [];
        public IRepository<BlockTemplate> TemplateRepo { get; } = Substitute.For<IRepository<BlockTemplate>>();
        public IRepository<PostDesign> DesignRepo { get; } = Substitute.For<IRepository<PostDesign>>();
        public IRepository<DocumentTemplate> DocumentRepo { get; } = Substitute.For<IRepository<DocumentTemplate>>();
        public IDisplaysApi Displays { get; } = Substitute.For<IDisplaysApi>();
        public IFieldsApi Fields { get; } = Bench.Fields();
        public IAccessScopes Access { get; } = Substitute.For<IAccessScopes>();

        public World()
        {
            TemplateRepo.ListAsync(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(Templates.ToList()));
            DesignRepo.ListAsync(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(Designs.ToList()));
            DocumentRepo.ListAsync(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(Documents.ToList()));
            Access.UserId.Returns("admin-1");
            Fields.GetFieldVersionAsync("block.missing", Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<FieldVersionInfo?>(null));
        }

        public Task<Result<BlockTemplateMigrationReport>> MigrateAsync(bool dryRun = false) =>
            new MigrateBlockTemplatesHandler(TemplateRepo, DesignRepo, DocumentRepo, Fields, Displays, Access, new TestClock())
                .Handle(new MigrateBlockTemplatesCommand(dryRun), default).AsTask();

        public Task<Result<BlockTemplateMigrationReport>> RevertAsync() =>
            new RevertBlockTemplateMigrationHandler(TemplateRepo, DesignRepo, DocumentRepo, Access, new TestClock())
                .Handle(new RevertBlockTemplateMigrationCommand(), default).AsTask();
    }

    private static Placement Of(DesignViews views, ViewKind view, string part) => views[view].AllPlacements.Single(p => p.Part == part);

    private const string Heading = "content:" + Samples.Heading;
    private const string Image = "content:" + Samples.Image;

    /// <summary>
    /// Template 1 (heading, tokens only) is used once in the design; template 2 (image, a part order) by the design's
    /// Mobile and Desktop views and by a document template; template 3's field is not in DynamicFields.
    /// </summary>
    private static World Sample()
    {
        var world = new World();
        world.Templates.AddRange(
        [
            Template(1, "block.heading", ViewKind.Mobile, tokens: ("align", "center")),
            Template(2, "block.image", ViewKind.Mobile, ["alt", "image"], tokens: ("width", "wide")),
            Template(3, "block.missing", ViewKind.Mobile, ["text"])
        ]);
        var sample = Samples.Design();
        var mobile = sample.Mobile with
        {
            Placements = [.. sample.Mobile.AllPlacements.Select(p => p.Part == Image ? p with { BlockTemplateId = 2 } : p),
                new Placement(Heading, "body", 5, Tokens: Samples.Tokens(("tone", "muted")), BlockTemplateId: 1)]
        };
        var desktop = sample.Desktop with { Placements = [.. sample.Desktop.AllPlacements.Select(p => p.Part == Image ? p with { BlockTemplateId = 2 } : p)] };
        var views = sample with { Mobile = mobile, Desktop = desktop };
        world.Designs.Add(WithId(PostDesign.Create(7, "pub-7", "post.news", 2, views, null, "editor-1", Now), 70));
        world.Documents.Add(WithId(DocumentTemplate.Create("Standard", null, "post.news", 2, sample with { Mobile = mobile with
        {
            Placements = [.. mobile.AllPlacements.Where(p => p.Part != Heading)]
        } }, "editor-1", Now), 80));
        return world;
    }

    [Fact]
    public async Task Templates_become_display_drafts_or_overrides_and_placements_follow()
    {
        var world = Sample();

        var report = (await world.MigrateAsync()).Value;

        report.Templates.Select(t => (t.TemplateId, t.Outcome)).ShouldBe([(1, "overrides"), (2, "display"), (3, "skipped")]);
        report.Templates[1].Display.ShouldBe("template-2");
        report.Templates[1].Placements.ShouldBe(3);
        report.PlacementsChanged.ShouldBe(4);
        await world.Displays.Received(1).SaveDraftAsync("block.image", "template-2", 0,
            Arg.Is<DisplayDraftSpec>(d => d.Trees.ContainsKey("default") && d.Trees.ContainsKey("mobile")), Arg.Any<CancellationToken>());

        var draft = world.Designs[0].Draft;
        Of(draft, ViewKind.Mobile, Image).Display.ShouldBe("template-2");
        Of(draft, ViewKind.Mobile, Image).BlockTemplateId.ShouldBe(2); // the way back
        Of(draft, ViewKind.Desktop, Image).Display.ShouldBe("template-2");
        var heading = Of(draft, ViewKind.Mobile, Heading);
        heading.Display.ShouldBeNull();
        heading.Tokens!["align"].ShouldBe("center");
        heading.Tokens["tone"].ShouldBe("muted");
        Of(world.Documents[0].Views, ViewKind.Mobile, Image).Display.ShouldBe("template-2");

        world.Templates[0].MigratedTo.ShouldBe("overrides");
        world.Templates[1].MigratedTo.ShouldBe("display:template-2");
        world.Templates[2].MigratedTo.ShouldBeNull();
        await world.DesignRepo.Received(1).UpdateAsync(world.Designs[0], Arg.Any<CancellationToken>());
        await world.DocumentRepo.Received(1).UpdateAsync(world.Documents[0], Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_second_run_changes_nothing()
    {
        var world = Sample();
        await world.MigrateAsync();
        var draft = JsonSerializer.Serialize(world.Designs[0].Draft);
        world.Displays.ClearReceivedCalls();
        world.DesignRepo.ClearReceivedCalls();

        var again = (await world.MigrateAsync()).Value;

        again.Templates.Select(t => t.Outcome).ShouldBe(["already", "already", "skipped"]);
        again.PlacementsChanged.ShouldBe(0);
        await world.Displays.DidNotReceiveWithAnyArgs().SaveDraftAsync(default!, default!, default, default!, default);
        await world.DesignRepo.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
        JsonSerializer.Serialize(world.Designs[0].Draft).ShouldBe(draft);
    }

    [Fact]
    public async Task A_placement_that_names_a_migrated_template_later_is_pointed_at_its_display()
    {
        var world = Sample();
        await world.MigrateAsync();
        var design = world.Designs[0];
        design.ReplaceDraft(BlockTemplateMigrationPlan.Change(design.Draft, ViewKind.Desktop, Image, p => p with { Display = null }), "editor-1", Now);

        var again = (await world.MigrateAsync()).Value;

        again.Templates[1].Outcome.ShouldBe("already");
        again.Templates[1].Placements.ShouldBe(1);
        Of(design.Draft, ViewKind.Desktop, Image).Display.ShouldBe("template-2");
    }

    [Fact]
    public async Task An_existing_draft_under_the_key_is_saved_over_at_its_version()
    {
        var world = Sample();
        world.Displays.VersionAsync("block.image", "template-2", Arg.Any<CancellationToken>()).Returns(Task.FromResult<int?>(4));

        await world.MigrateAsync();

        await world.Displays.Received(1).SaveDraftAsync("block.image", "template-2", 4, Arg.Any<DisplayDraftSpec>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_draft_DynamicFields_refuses_leaves_the_template_as_it_was()
    {
        var world = Sample();
        world.Displays.SaveDraftAsync(default!, default!, default, default!, default).ReturnsForAnyArgs<Task>(
            _ => throw new ExternalApiException("DynamicFields", 403, "dynamicfields.displays is required"));

        var report = (await world.MigrateAsync()).Value;

        report.Templates[1].Outcome.ShouldBe("skipped");
        report.Templates[1].Note!.ShouldContain("dynamicfields.displays");
        world.Templates[1].MigratedTo.ShouldBeNull();
        Of(world.Designs[0].Draft, ViewKind.Mobile, Image).Display.ShouldBeNull();
    }

    [Fact]
    public async Task A_dry_run_reports_and_changes_nothing()
    {
        var world = Sample();

        var report = (await world.MigrateAsync(dryRun: true)).Value;

        report.DryRun.ShouldBeTrue();
        report.Templates.Select(t => t.Outcome).ShouldBe(["overrides", "display", "skipped"]);
        await world.Displays.DidNotReceiveWithAnyArgs().SaveDraftAsync(default!, default!, default, default!, default);
        await world.DesignRepo.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
        await world.TemplateRepo.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Fact]
    public async Task Revert_puts_the_placements_back_and_keeps_later_edits()
    {
        var world = Sample();
        var before = world.Designs[0].Draft;
        await world.MigrateAsync();
        // An editor changed the Desktop image since: it names another display now, and no template.
        var design = world.Designs[0];
        design.ReplaceDraft(BlockTemplateMigrationPlan.Change(design.Draft, ViewKind.Desktop, Image, p => p with { Display = "card", BlockTemplateId = null }),
            "editor-1", Now);

        var report = (await world.RevertAsync()).Value;

        report.Templates.Select(t => (t.TemplateId, t.Outcome)).ShouldBe([(1, "reverted"), (2, "reverted")]);
        Of(design.Draft, ViewKind.Mobile, Image).Display.ShouldBeNull();
        Of(design.Draft, ViewKind.Mobile, Heading).Tokens.ShouldBe(Of(before, ViewKind.Mobile, Heading).Tokens);
        Of(design.Draft, ViewKind.Desktop, Image).Display.ShouldBe("card");
        Of(world.Documents[0].Views, ViewKind.Mobile, Image).Display.ShouldBeNull();
        world.Templates.ShouldAllBe(t => t.MigratedTo == null && t.MigrationJson == null);
    }

    [Fact]
    public async Task Only_a_signed_in_caller_migrates()
    {
        var world = Sample();
        world.Access.UserId.Returns((string?)null);

        (await world.MigrateAsync()).Status.ShouldBe(ResultStatus.Unauthorized);
        (await world.RevertAsync()).Status.ShouldBe(ResultStatus.Unauthorized);
    }

    [Fact]
    public void The_record_survives_JSON()
    {
        var record = new TemplateMigrationRecord("template-2",
            [new(MigrationOwnerKind.DocumentTemplate, 80, ViewKind.Tablet, Image, null, Samples.Tokens(("tone", "muted")))]);

        var back = TemplateMigrationRecord.Parse(record.ToJson())!;

        back.Display.ShouldBe("template-2");
        back.Placements.ShouldHaveSingleItem().ShouldBe(record.Placements[0] with { TokensBefore = back.Placements[0].TokensBefore });
        back.Placements[0].TokensBefore!["tone"].ShouldBe("muted");
        TemplateMigrationRecord.Parse("not json").ShouldBeNull();
        JsonNode.Parse(record.ToJson())!["placements"]![0]!["owner"]!.GetValue<string>().ShouldBe("DocumentTemplate");
    }
}
