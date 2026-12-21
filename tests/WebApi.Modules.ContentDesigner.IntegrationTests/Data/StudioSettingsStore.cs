using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.SettingsAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Data;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

namespace soft.square.net.WebApi.Modules.ContentDesigner.IntegrationTests.Data;

/// <summary>
/// The tenant's «الاستوديو الجديد» setting through the real mapping (new studio layout plan, S1, decision 2): a tenant that
/// was there before has no row and so has it off; a tenant created after gets a row with it on; each tenant has its own.
/// </summary>
public sealed class StudioSettingsStore : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly ContentDesignerDatabase _database = new();

    public void Dispose() => _database.Dispose();

    private async Task<string> ReadAsync(string tenant)
    {
        await using var context = _database.For(tenant);
        return (await new GetStudioSettingsHandler(new EfRepository<StudioSettings>(context)).Handle(new GetStudioSettingsQuery(), Ct)).Value.NewStudio;
    }

    [Fact]
    public async Task An_existing_tenant_has_no_row_and_the_setting_is_off()
    {
        (await ReadAsync("old")).ShouldBe("off");
        StudioSettings.DefaultMode.ShouldBe(NewStudioModes.Off);
    }

    [Fact]
    public async Task A_new_tenant_is_seeded_with_the_setting_on_and_only_once()
    {
        await using (var context = _database.For("fresh"))
        {
            await SeedStudioDefaults.WriteAsync(context, TimeProvider.System, Ct);
            await SeedStudioDefaults.WriteAsync(context, TimeProvider.System, Ct); // a second run adds nothing
        }

        (await ReadAsync("fresh")).ShouldBe("on");
        (await ReadAsync("old")).ShouldBe("off"); // another tenant of the same database is untouched
        await using var check = _database.For("fresh");
        check.StudioSettings.Count().ShouldBe(1);
    }

    [Fact]
    public async Task The_admin_changes_it_and_it_stays_one_row()
    {
        var access = Substitute.For<IAccessScopes>();
        access.UserId.Returns("admin-1");
        access.HasPermissionAsync(default!, default).ReturnsForAnyArgs(Task.FromResult(true));
        access.HasPermissionAsync(default!, default!, default).ReturnsForAnyArgs(Task.FromResult(true));
        foreach (var mode in new[] { "new-users", "on", "off" })
        {
            await using var context = _database.For("acme");
            var handler = new SetStudioSettingsHandler(new EfRepository<StudioSettings>(context), access,
                new DesignRights(access, Substitute.For<UseCases.Ports.IContentApi>(), Microsoft.Extensions.Options.Options.Create(new ContentDesignerOptions())), TimeProvider.System);
            (await handler.Handle(new SetStudioSettingsCommand(mode), Ct)).Value.NewStudio.ShouldBe(mode);
        }

        (await ReadAsync("acme")).ShouldBe("off");
        await using var check = _database.For("acme");
        check.StudioSettings.Count().ShouldBe(1);
    }

    [Fact]
    public async Task Drawing_pages_through_displays_is_off_until_switched_on_and_each_setting_keeps_the_other()
    {
        var access = Substitute.For<IAccessScopes>();
        access.UserId.Returns("admin-1");
        access.HasPermissionAsync(default!, default).ReturnsForAnyArgs(Task.FromResult(true));
        access.HasPermissionAsync(default!, default!, default).ReturnsForAnyArgs(Task.FromResult(true));
        async Task<Ardalis.Result.Result<StudioSettingsDto>> SetAsync(string? newStudio = null, bool? draw = null)
        {
            await using var context = _database.For("acme");
            return await new SetStudioSettingsHandler(new EfRepository<StudioSettings>(context), access,
                    new DesignRights(access, Substitute.For<UseCases.Ports.IContentApi>(), Microsoft.Extensions.Options.Options.Create(new ContentDesignerOptions())), TimeProvider.System)
                .Handle(new SetStudioSettingsCommand(newStudio, draw), Ct);
        }

        await using (var context = _database.For("fresh")) await SeedStudioDefaults.WriteAsync(context, TimeProvider.System, Ct);
        await using (var context = _database.For("fresh")) context.StudioSettings.Single().DrawDisplays.ShouldBeFalse(); // a new tenant too

        (await SetAsync(draw: true)).Value.ShouldBe(new StudioSettingsDto("off", true)); // a tenant without a row
        (await SetAsync("on")).Value.ShouldBe(new StudioSettingsDto("on", true));
        (await SetAsync(draw: false)).Value.ShouldBe(new StudioSettingsDto("on", false));
        (await SetAsync()).IsSuccess.ShouldBeFalse(); // nothing asked for
        await using var check = _database.For("acme");
        check.StudioSettings.Single().DrawDisplays.ShouldBeFalse();
    }
}
