using Ardalis.Specification;
using Microsoft.Extensions.Options;
using soft.square.net.DynamicFields.Rendering;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary>
/// Views on published pages, phase 2: a publication keeps the DynamicFields displays its web pages can use, and stops
/// only when a display a block names cannot be read.
/// </summary>
public class PublishedDisplaysTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly IDisplaysApi _displays = Substitute.For<IDisplaysApi>();
    private readonly Dictionary<DisplayRef, ResolvedDisplay> _has = [];
    private readonly List<DisplayRef> _asked = [];
    private Func<DisplayRef, bool> _fails = _ => false;

    public PublishedDisplaysTests() =>
        _displays.ReadAsync(Arg.Any<IReadOnlyCollection<DisplayRef>>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var refs = call.Arg<IReadOnlyCollection<DisplayRef>>();
            _asked.AddRange(refs);
            if (refs.Any(_fails)) throw new ExternalApiException("DynamicFields", 503, "down");
            return refs.Where(_has.ContainsKey).ToDictionary(r => r, r => (ResolvedDisplay?)_has[r]);
        });

    private void Has(string field, string key, int revision = 1, int version = 1, DisplayNode? tree = null, DisplayNode? mobile = null) =>
        _has[new DisplayRef(field, version, key)] = new ResolvedDisplay(key, revision, null, null, new DisplayTrees(tree ?? Stack("root"), mobile));

    private static DisplayNode Stack(string id, params DisplayNode[] nodes) => new() { Kind = NodeKinds.Stack, Id = id, Nodes = nodes };

    private static DisplayNode Children(string display) => new() { Kind = NodeKinds.Children, Id = "children", Default = display };

    private static DesignViews Naming(string content, string display, params ViewKind[] kinds)
    {
        var views = ViewsMigration.Migrate(Samples.Design());
        ViewDesign Named(ViewDesign view) => view with
        {
            Placements = [.. view.AllPlacements.Select(p => p.Part == "content:" + content ? p with { Display = display } : p)]
        };
        foreach (var kind in kinds)
            views = kind switch
            {
                ViewKind.Mobile => views with { Mobile = Named(views.Mobile) },
                ViewKind.Desktop => views with { Desktop = Named(views.Desktop) },
                ViewKind.Amp => views with { Amp = Named(views.Amp) },
                _ => throw new NotSupportedException()
            };
        return views;
    }

    private DesignWorkbench Workbench(bool withDisplays = true)
    {
        var templates = Substitute.For<IReadRepository<BlockTemplate>>();
        templates.ListAsync(Arg.Any<ISpecification<BlockTemplate>>(), Arg.Any<CancellationToken>()).Returns([]);
        return new DesignWorkbench(Bench.Fields(), templates, Options.Create(Bench.Options), Bench.Renderer(), Bench.Tenant(), Bench.Terms(),
            displays: withDisplays ? _displays : null);
    }

    private async Task<KeptDisplays> KeepAsync(DesignViews views, JsonElement live = default) =>
        await Workbench().DisplaysToKeepAsync(views, [], Samples.Post(), live, Ct);

    private static string[] Names(KeptDisplays kept) =>
        [.. kept.Displays.ShouldNotBeNull().Select(d => $"{d.Field}/{d.Key}@{string.Join(',', d.Versions)}")];

    [Fact]
    public async Task The_default_of_every_block_and_the_display_a_placement_names_are_kept()
    {
        Has("block.paragraph", "default");
        Has("block.image", "default", revision: 4);
        Has("block.image", "wide", revision: 2);
        Has("block.quote", "default"); // no such block in the post

        var kept = await KeepAsync(Naming(Samples.Image, "wide", ViewKind.Desktop));

        Names(kept).ShouldBe(["block.image/default@1", "block.image/wide@1", "block.paragraph/default@1"]);
        kept.NamedUnread.ShouldBeFalse();
        var wide = kept.Displays![1].Display.Deserialize<ResolvedDisplay>(RenderJson.Options)!;
        wide.Revision.ShouldBe(2);
        wide.Trees.Default.Id.ShouldBe("root");
    }

    [Fact]
    public async Task A_display_only_the_amp_view_names_is_not_asked_for()
    {
        Has("block.image", "wide");
        Names(await KeepAsync(Naming(Samples.Image, "wide", ViewKind.Amp))).ShouldBeEmpty();
        _asked.ShouldNotContain(r => r.Key == "wide");
    }

    [Fact]
    public async Task The_displays_a_display_shows_its_children_with_are_kept_for_every_screen()
    {
        // The gallery shows its images as "tile", and on phones as "strip".
        Has("block.gallery", "default", tree: Stack("g", Children("tile")), mobile: Stack("m", Children("strip")));
        Has("block.image", "tile");
        Has("block.image", "strip");

        Names(await KeepAsync(Samples.Design())).ShouldBe(["block.gallery/default@1", "block.image/strip@1", "block.image/tile@1"]);
    }

    [Fact]
    public async Task Nested_blocks_and_the_version_readers_get_now_are_covered_and_a_display_is_kept_once()
    {
        // Readers still get the version of the post whose paragraph was made with version 3.
        var live = JsonDocument.Parse(Samples.DocumentJson.Replace("\"block.paragraph\", \"schemaVersion\": 1", "\"block.paragraph\", \"schemaVersion\": 3")).RootElement;
        Has("block.paragraph", "default", revision: 5, version: 1);
        Has("block.paragraph", "default", revision: 5, version: 3);

        Names(await KeepAsync(Samples.Design(), live)).ShouldBe(["block.paragraph/default@1,3"]);
    }

    [Fact]
    public async Task A_draft_is_never_kept()
    {
        _has[new DisplayRef("block.image", 1, "default")] = new ResolvedDisplay("default", 0, null, null, new DisplayTrees(Stack("d")), IsDraft: true);
        Names(await KeepAsync(Samples.Design())).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_named_display_that_cannot_be_read_is_reported()
    {
        _fails = r => r.Key == "wide";
        var kept = await KeepAsync(Naming(Samples.Image, "wide", ViewKind.Mobile));
        kept.NamedUnread.ShouldBeTrue();
        kept.Displays.ShouldBeNull();
    }

    [Fact]
    public async Task Without_the_default_displays_the_design_keeps_none_and_can_be_published()
    {
        _fails = _ => true;
        var kept = await KeepAsync(Samples.Design());
        kept.NamedUnread.ShouldBeFalse();
        kept.Displays.ShouldBeNull();
    }

    [Fact]
    public async Task A_design_shown_through_a_page_display_keeps_none_of_its_blocks()
    {
        Has("block.image", "default");
        Names(await KeepAsync(Samples.Design() with { Format = "full-visual" })).ShouldBeEmpty();
        _asked.ShouldBeEmpty();
    }

    // ---- The publish command ----

    private readonly IRepository<PostDesign> _designs = Substitute.For<IRepository<PostDesign>>();

    private async Task<(Result<PostDesignDto> Result, PostDesign Design)> PublishAsync(DesignViews views, PostDesign? again = null, bool withDisplays = true)
    {
        var access = Substitute.For<IAccessScopes>();
        access.UserId.Returns("desk");
        Bench.AllowEverything(access);
        var content = Substitute.For<IContentApi>();
        content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(Samples.Post());
        var design = again ?? PostDesign.Create(7, "pub-7", "post.news", 2, views, null, "editor-1", TestClock.Start);
        _designs.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>()).Returns(design);
        var result = await new PublishDesignHandler(_designs, content, Workbench(withDisplays), access, Bench.Rights(access, content), Bench.Gate(),
            Bench.Events(), new TestClock()).Handle(new PublishDesignCommand(7, design.Version), Ct);
        return (result, design);
    }

    [Fact]
    public async Task Publishing_keeps_the_displays_as_they_are_and_publishing_again_takes_the_new_ones()
    {
        Has("block.image", "default", revision: 1);
        var (result, design) = await PublishAsync(Samples.Design());
        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors));
        Revision(design).ShouldBe(1);

        Has("block.image", "default", revision: 2);
        Revision(design).ShouldBe(1);

        (await PublishAsync(Samples.Design(), design)).Result.IsSuccess.ShouldBeTrue();
        Revision(design).ShouldBe(2);

        design.Unpublish("desk", TestClock.Start);
        design.PublishedDisplays.ShouldBeNull();

        static int Revision(PostDesign d) => d.PublishedDisplays.ShouldNotBeNull().ShouldHaveSingleItem().Display.GetProperty("revision").GetInt32();
    }

    [Fact]
    public async Task A_design_is_not_published_while_a_display_it_names_cannot_be_read()
    {
        _fails = r => r.Key == "wide";
        var (result, design) = await PublishAsync(Naming(Samples.Image, "wide", ViewKind.Mobile));
        result.Status.ShouldBe(ResultStatus.Unavailable);
        result.Errors.ShouldContain("The design cannot be published now: a display one of its blocks names could not be read. Try again later.");
        design.Published.ShouldBeNull();
        await _designs.DidNotReceiveWithAnyArgs().UpdateAsync(default!, Ct);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_design_that_names_no_display_is_published_without_them(bool withDisplays)
    {
        _fails = _ => true;
        var (result, design) = await PublishAsync(Samples.Design(), withDisplays: withDisplays);
        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors));
        design.PublishedDisplays.ShouldBeNull();
    }
}
