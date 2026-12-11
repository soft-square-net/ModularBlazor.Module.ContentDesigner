using Ardalis.Specification;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.SettingsAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Formats;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary>
/// The new studio permissions (new studio layout plan, S1): <c>structure</c>, <c>views</c>, <c>source</c> and
/// <c>layouts.manage</c>. Seeded by implication so nobody loses a command (arrange gives structure and views, read gives
/// source, a tenant admin gives layouts.manage); a tenant that tightens turns the implication off and grants them.
/// </summary>
public class StudioPermissionsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly Guid Unit = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly ContentPost Post = Samples.Post() with { UnitId = Unit, UnitPath = null };
    private static string UnitScope => DesignRights.ScopesOf(Post).Single(s => s.StartsWith("unit:", StringComparison.Ordinal));

    private readonly IContentApi _content = Substitute.For<IContentApi>();
    private readonly IRepository<PostDesign> _designs = Substitute.For<IRepository<PostDesign>>();

    public StudioPermissionsTests()
    {
        _content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(Post);
        _designs.FirstOrDefaultAsync(Arg.Any<ISpecification<PostDesign>>(), Arg.Any<CancellationToken>())
            .Returns(PostDesign.Create(7, "pub-7", "post.news", 2, Samples.Design(), null, "editor-1", TestClock.Start));
    }

    private DesignRights Rights(IAccessScopes access, bool imply = true) =>
        new(access, _content, Options.Create(new ContentDesignerOptions { Studio = new StudioOptions { ImplyNewPermissions = imply } }));

    private static IAccessScopes Caller(params string[] permissions) =>
        Bench.Grants([.. permissions.Select(p => (p, UnitScope)), .. permissions.Select(p => (p, "tenant"))]);

    // ───────────── the permissions ─────────────

    [Fact]
    public void The_manifest_declares_the_four_new_permissions_and_the_old_ones()
    {
        ContentDesignerPermissions.All.Select(p => p.Name).ShouldBe(
        [
            "contentdesigner.read", "contentdesigner.arrange", "contentdesigner.templates", "contentdesigner.publish",
            "contentdesigner.structure", "contentdesigner.views", "contentdesigner.source", "contentdesigner.layouts.manage"
        ]);
        ContentDesignerPermissions.All.ShouldAllBe(p => !string.IsNullOrWhiteSpace(p.Description));
    }

    [Theory]
    [InlineData("contentdesigner.structure", "contentdesigner.arrange")]
    [InlineData("contentdesigner.views", "contentdesigner.arrange")]
    [InlineData("contentdesigner.source", "contentdesigner.read")]
    [InlineData("contentdesigner.layouts.manage", "access.grants.manage")]
    public void A_new_permission_is_implied_by_the_right_that_gave_the_command_before(string permission, string implied) =>
        ContentDesignerPermissions.ImpliedBy(permission).ShouldBe(implied);

    [Fact]
    public void The_old_permissions_are_implied_by_nothing()
    {
        foreach (var permission in new[] { "contentdesigner.read", "contentdesigner.arrange", "contentdesigner.templates", "contentdesigner.publish" })
            ContentDesignerPermissions.ImpliedBy(permission).ShouldBeNull();
    }

    [Fact]
    public void The_new_permissions_have_an_arabic_name_first()
    {
        var before = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo("ar-EG");
            ContentDesignerPermissions.DisplayName(ContentDesignerPermissions.Structure).ShouldBe("تغيير البنية");
            ContentDesignerPermissions.DisplayName(ContentDesignerPermissions.Views).ShouldBe("إدارة العروض");
            ContentDesignerPermissions.DisplayName(ContentDesignerPermissions.Source).ShouldBe("الاطلاع على المخرجات المولَّدة");
            ContentDesignerPermissions.DisplayName(ContentDesignerPermissions.LayoutsManage).ShouldBe("إدارة تخطيطات الاستوديو");
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = before; }
    }

    // ───────────── what the rights say (the studio's commands) ─────────────

    [Fact]
    public async Task Nobody_who_arranges_loses_a_command_or_a_pane()
    {
        // An arranger (who reads) before the new permissions existed: no structure, views or source grant at all.
        var rights = await Rights(Caller("contentdesigner.read", "contentdesigner.arrange")).EvaluateAsync(7, Post, Ct);

        rights.CanArrange.ShouldBeTrue();
        rights.CanStructure.ShouldBe(true);
        rights.CanViews.ShouldBe(true);
        rights.CanSource.ShouldBe(true);
        rights.CanManageLayouts.ShouldBe(false); // the admin's, not the arranger's
    }

    [Fact]
    public async Task A_reader_keeps_the_outputs_but_cannot_change_the_design()
    {
        var rights = await Rights(Caller("contentdesigner.read")).EvaluateAsync(7, Post, Ct);

        rights.CanSource.ShouldBe(true);
        rights.CanStructure.ShouldBe(false);
        rights.CanViews.ShouldBe(false);
    }

    [Fact]
    public async Task A_tenant_admin_manages_the_layouts()
    {
        (await Rights(Caller("access.grants.manage")).EvaluateAsync(7, Post, Ct)).CanManageLayouts.ShouldBe(true);
        (await Rights(Caller("contentdesigner.layouts.manage")).EvaluateAsync(7, Post, Ct)).CanManageLayouts.ShouldBe(true);
        (await Rights(Caller("contentdesigner.arrange")).EvaluateAsync(7, Post, Ct)).CanManageLayouts.ShouldBe(false);
    }

    [Fact]
    public async Task A_tenant_that_tightens_grants_the_new_permissions_to_the_roles_it_wants()
    {
        // Implication off: arrange and read are no longer enough.
        var arranger = await Rights(Caller("contentdesigner.read", "contentdesigner.arrange"), imply: false).EvaluateAsync(7, Post, Ct);
        arranger.CanArrange.ShouldBeTrue();
        arranger.CanStructure.ShouldBe(false);
        arranger.CanViews.ShouldBe(false);
        arranger.CanSource.ShouldBe(false);

        var designer = await Rights(Caller("contentdesigner.arrange", "contentdesigner.structure", "contentdesigner.views", "contentdesigner.source"), imply: false)
            .EvaluateAsync(7, Post, Ct);
        designer.CanStructure.ShouldBe(true);
        designer.CanViews.ShouldBe(true);
        designer.CanSource.ShouldBe(true);
    }

    [Fact]
    public async Task Structure_and_views_also_need_the_right_to_arrange_this_post()
    {
        var rights = await Rights(Caller("contentdesigner.structure", "contentdesigner.views")).EvaluateAsync(7, Post, Ct);

        rights.CanArrange.ShouldBeFalse();
        rights.CanStructure.ShouldBe(false);
        rights.CanViews.ShouldBe(false);
    }

    // ───────────── the view commands (V1 endpoints) ─────────────

    private ValueTask<Result<PostDesignDto>> Fork(IAccessScopes access, bool imply) =>
        new ForkViewHandler(_designs, access, Rights(access, imply), TimeProvider.System)
            .Handle(new ForkViewCommand(7, ViewKind.Tablet, 0), Ct);

    [Fact]
    public async Task An_arranger_forks_a_view_while_arrange_implies_views()
    {
        var result = await Fork(Caller("contentdesigner.arrange"), imply: true);

        result.Status.ShouldNotBe(ResultStatus.Forbidden, string.Join("; ", result.Errors));
    }

    [Fact]
    public async Task Forking_a_view_is_refused_without_the_views_permission_once_the_tenant_tightens()
    {
        var result = await Fork(Caller("contentdesigner.arrange"), imply: false);

        result.Status.ShouldBe(ResultStatus.Forbidden);
        result.Errors.ShouldContain(e => e.Contains("contentdesigner.views"));
        await _designs.DidNotReceive().UpdateAsync(Arg.Any<PostDesign>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Forking_a_view_works_with_the_views_permission_when_the_tenant_tightens()
    {
        var result = await Fork(Caller("contentdesigner.arrange", "contentdesigner.views"), imply: false);

        result.Status.ShouldNotBe(ResultStatus.Forbidden, string.Join("; ", result.Errors));
    }

    [Fact]
    public async Task Linking_and_re_syncing_are_refused_without_views_too()
    {
        var access = Caller("contentdesigner.arrange");
        var link = await new LinkViewHandler(_designs, access, Rights(access, false), TimeProvider.System)
            .Handle(new LinkViewCommand(7, ViewKind.Tablet, 0, ViewKind.Mobile), Ct);
        var resync = await new ResyncViewHandler(_designs, Substitute.For<IReadRepository<PostDesignRevision>>(), access, Rights(access, false), TimeProvider.System)
            .Handle(new ResyncViewCommand(7, ViewKind.Tablet, 0), Ct);

        link.Status.ShouldBe(ResultStatus.Forbidden);
        resync.Status.ShouldBe(ResultStatus.Forbidden);
    }

    [Fact]
    public async Task Without_the_right_to_arrange_the_refusal_is_the_arrange_one()
    {
        var access = Caller("contentdesigner.views");

        var result = await Fork(access, imply: false);

        result.Status.ShouldBe(ResultStatus.Forbidden);
        result.Errors.ShouldNotContain(e => e.Contains("contentdesigner.views"));
    }

    // ───────────── the output endpoints ─────────────

    private readonly IReadRepository<PostDesign> _reads = Substitute.For<IReadRepository<PostDesign>>();

    private ValueTask<Result<PreviewDto>> Preview(IAccessScopes access, bool imply) =>
        new PreviewDesignHandler(_reads, _content, Bench.Workbench(), Rights(access, imply)).Handle(new PreviewDesignQuery(7, Views: Samples.Design()), Ct);

    [Fact]
    public async Task The_outputs_are_open_to_a_reader_while_read_implies_source()
    {
        var result = await Preview(Caller("contentdesigner.read"), imply: true);

        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors));
    }

    [Fact]
    public async Task The_outputs_need_the_source_permission_once_the_tenant_tightens()
    {
        (await Preview(Caller("contentdesigner.read"), imply: false)).Status.ShouldBe(ResultStatus.Forbidden);
        (await Preview(Caller("contentdesigner.read", "contentdesigner.source"), imply: false)).IsSuccess.ShouldBeTrue();
    }

    private ValueTask<Result<FormatSuggestions>> Suggest(IAccessScopes access, bool imply)
    {
        var displays = Substitute.For<IDisplaysApi>();
        displays.ListAsync(default!, default).ReturnsForAnyArgs(Task.FromResult<IReadOnlyList<DisplayInfo>>([]));
        return new SuggestFormatsHandler(_content, displays, _reads, Rights(access, imply)).Handle(new SuggestFormatsQuery(7, "Desktop"), Ct);
    }

    [Fact]
    public async Task The_formats_follow_the_same_rule_as_the_outputs()
    {
        (await Suggest(Caller("contentdesigner.read"), imply: true)).IsSuccess.ShouldBeTrue();
        (await Suggest(Caller("contentdesigner.read"), imply: false)).Status.ShouldBe(ResultStatus.Forbidden);
        (await Suggest(Caller("contentdesigner.source"), imply: false)).IsSuccess.ShouldBeTrue();
    }

    // ───────────── the tenant's setting ─────────────

    [Fact]
    public async Task The_setting_is_off_for_a_tenant_without_a_row()
    {
        var settings = Substitute.For<IReadRepository<StudioSettings>>();
        settings.FirstOrDefaultAsync(Arg.Any<ISpecification<StudioSettings>>(), Arg.Any<CancellationToken>()).Returns((StudioSettings?)null);

        (await new GetStudioSettingsHandler(settings).Handle(new GetStudioSettingsQuery(), Ct)).Value.NewStudio.ShouldBe("off");
    }

    [Fact]
    public async Task Only_who_manages_the_layouts_changes_the_setting_and_only_to_a_known_mode()
    {
        var store = Substitute.For<IRepository<StudioSettings>>();
        store.FirstOrDefaultAsync(Arg.Any<ISpecification<StudioSettings>>(), Arg.Any<CancellationToken>()).Returns((StudioSettings?)null);
        ValueTask<Result<StudioSettingsDto>> Set(IAccessScopes access, string mode) =>
            new SetStudioSettingsHandler(store, access, Rights(access, imply: false), TimeProvider.System).Handle(new SetStudioSettingsCommand(mode), Ct);

        (await Set(Caller("contentdesigner.arrange"), "on")).Status.ShouldBe(ResultStatus.Forbidden);
        (await Set(Caller("contentdesigner.layouts.manage"), "sometimes")).Status.ShouldBe(ResultStatus.Invalid);
        (await Set(Caller("contentdesigner.layouts.manage"), "new-users")).Value.NewStudio.ShouldBe("new-users");
        await store.Received(1).AddAsync(Arg.Is<StudioSettings>(s => s.NewStudio == "new-users"), Arg.Any<CancellationToken>());
    }
}
