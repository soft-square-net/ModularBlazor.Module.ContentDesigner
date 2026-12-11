using Ardalis.Result;
using System.Text;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.SettingsAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

namespace soft.square.net.WebApi.Modules.ContentDesigner.IntegrationTests.Data;

/// <summary>
/// The tenant's default layouts through the real mapping (new studio layout plan, S5): the handlers behind
/// <c>GET/PUT/DELETE /studio-layouts</c> over the tenant database. Anyone reads; only <c>contentdesigner.layouts.manage</c>
/// writes; one row per tenant and workspace; each tenant has its own; a value is at most 16 KiB.
/// </summary>
public sealed class StudioLayoutDefaultsStore : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Layout = """{"version":1,"root":null,"left":[],"right":[]}""";
    private readonly ContentDesignerDatabase _database = new();

    public void Dispose() => _database.Dispose();

    private static IAccessScopes Caller(bool manages)
    {
        var access = Substitute.For<IAccessScopes>();
        access.UserId.Returns("admin-1");
        access.HasPermissionAsync(default!, default).ReturnsForAnyArgs(Task.FromResult(manages));
        access.HasPermissionAsync(default!, default!, default).ReturnsForAnyArgs(Task.FromResult(manages));
        return access;
    }

    private static DesignRights Rights(IAccessScopes access) =>
        new(access, Substitute.For<UseCases.Ports.IContentApi>(), Microsoft.Extensions.Options.Options.Create(new ContentDesignerOptions()));

    private async Task<IReadOnlyList<StudioLayoutDefaultDto>> ListAsync(string tenant)
    {
        await using var context = _database.For(tenant);
        return (await new ListStudioLayoutDefaultsHandler(new EfRepository<StudioLayoutDefault>(context), Substitute.For<UseCases.Ports.IOrganizationApi>()).Handle(new ListStudioLayoutDefaultsQuery(), Ct)).Value;
    }

    private async Task<Result<StudioLayoutDefaultDto>> SetAsync(string tenant, string workspace, string? layout, string[]? hidden, bool manages = true)
    {
        await using var context = _database.For(tenant);
        var access = Caller(manages);
        return await new SetStudioLayoutDefaultHandler(new EfRepository<StudioLayoutDefault>(context), access, Rights(access), TimeProvider.System, Substitute.For<UseCases.Ports.IOrganizationApi>())
            .Handle(new SetStudioLayoutDefaultCommand(workspace, layout, hidden), Ct);
    }

    private async Task<Result> RestoreAsync(string tenant, string workspace, bool manages = true)
    {
        await using var context = _database.For(tenant);
        var access = Caller(manages);
        return await new RestoreStudioLayoutDefaultHandler(new EfRepository<StudioLayoutDefault>(context), access, Rights(access)).Handle(new RestoreStudioLayoutDefaultCommand(workspace), Ct);
    }

    [Fact]
    public async Task A_tenant_without_defaults_lists_none()
    {
        (await ListAsync("fresh")).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_admin_sets_a_default_and_everyone_reads_it()
    {
        var saved = (await SetAsync("acme", "editor", Layout, ["ai", "seo"])).Value;
        saved.Workspace.ShouldBe("editor");
        saved.UpdatedBy.ShouldBe("admin-1");

        var read = await ListAsync("acme"); // the list handler asks for no permission: any studio user reads
        read.Count.ShouldBe(1);
        read[0].Layout.ShouldBe(Layout);
        read[0].Hidden.ShouldBe(["ai", "seo"]);
    }

    [Fact]
    public async Task Setting_it_again_changes_the_same_row_and_each_workspace_has_its_own()
    {
        await SetAsync("acme", "editor", null, ["ai"]);
        await SetAsync("acme", "editor", Layout, []);
        await SetAsync("acme", "admin", null, ["history"]);

        var rows = await ListAsync("acme");
        rows.Select(r => r.Workspace).ShouldBe(["editor", "admin"]); // in workspace order
        rows.Single(r => r.Workspace == "editor").Layout.ShouldBe(Layout);
        rows.Single(r => r.Workspace == "editor").Hidden.ShouldBeEmpty();
        await using var check = _database.For("acme");
        check.StudioLayoutDefaults.Count().ShouldBe(2);
    }

    [Fact]
    public async Task Another_tenant_is_untouched()
    {
        await SetAsync("acme", "designer", Layout, null);

        (await ListAsync("other")).ShouldBeEmpty();
    }

    [Fact]
    public async Task Without_layouts_manage_nothing_is_written_or_removed()
    {
        await SetAsync("acme", "editor", Layout, null);

        (await SetAsync("acme", "editor", null, ["ai"], manages: false)).IsSuccess.ShouldBeFalse();
        (await RestoreAsync("acme", "editor", manages: false)).IsSuccess.ShouldBeFalse();

        (await ListAsync("acme")).Single().Hidden.ShouldBeEmpty();
    }

    [Fact]
    public async Task Restoring_removes_the_default_and_is_idempotent()
    {
        await SetAsync("acme", "writer", Layout, null);

        (await RestoreAsync("acme", "writer")).IsSuccess.ShouldBeTrue();
        (await RestoreAsync("acme", "writer")).IsSuccess.ShouldBeTrue();

        (await ListAsync("acme")).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_bad_workspace_a_big_layout_and_a_required_pane_are_refused()
    {
        (await SetAsync("acme", "boss", Layout, null)).IsSuccess.ShouldBeFalse();
        (await SetAsync("acme", "editor", "[1,2]", null)).IsSuccess.ShouldBeFalse();
        (await SetAsync("acme", "editor", "{\"x\":\"" + new string('a', 16 * 1024) + "\"}", null)).IsSuccess.ShouldBeFalse();
        (await SetAsync("acme", "editor", Layout, ["canvas"])).IsSuccess.ShouldBeFalse();
        (await SetAsync("acme", "editor", Layout, ["layouts"])).IsSuccess.ShouldBeFalse();

        (await ListAsync("acme")).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_value_just_under_16_KiB_is_kept_with_an_Arabic_text()
    {
        var layout = "{\"title\":\"" + new string('ع', (16 * 1024 - 20) / 2) + "\"}";
        Encoding.UTF8.GetByteCount(layout).ShouldBeLessThanOrEqualTo(16 * 1024);

        (await SetAsync("acme", "designer", layout, null)).IsSuccess.ShouldBeTrue();
        (await ListAsync("acme")).Single().Layout.ShouldBe(layout);
    }
}
