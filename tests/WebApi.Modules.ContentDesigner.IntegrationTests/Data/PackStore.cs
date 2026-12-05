using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Packs;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate.Specifications;
using soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Data;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Packs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.IntegrationTests.Data;

/// <summary>Templates as a configuration pack, through the real repositories: exported from one tenant, installed into others.</summary>
public sealed class PackStore : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);
    private readonly ContentDesignerDatabase _database = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    private static IAccessScopes Access(params string[] permissions)
    {
        var access = Substitute.For<IAccessScopes>();
        access.UserId.Returns("u1");
        access.HasPermissionAsync(default!, default)
            .ReturnsForAnyArgs(call => Task.FromResult(permissions.Length == 0 || permissions.Contains(call.Arg<string>())));
        return access;
    }

    private async Task<T> WithAsync<T>(string tenant, Func<DesignPackContributor, Task<T>> work, IAccessScopes? access = null)
    {
        await using var context = _database.For(tenant);
        var content = Substitute.For<IContentApi>();
        var displays = Substitute.For<IDisplaysApi>();
        displays.ListAsync(default!, default).ReturnsForAnyArgs(call => Task.FromResult<IReadOnlyList<DisplayInfo>>(
            call.Arg<string>() == "block.image" ? [new DisplayInfo("default", new Dictionary<string, string>(), true)] : []));
        access ??= Access();
        var options = Options.Create(new ContentDesignerOptions());
        return await work(new DesignPackContributor(new EfRepository<PostDesign>(context), new EfRepository<DocumentTemplate>(context),
            new EfRepository<BlockTemplate>(context), new EfRepository<BlockTemplate>(context), content, displays, access,
            new DesignRights(access, content, options), new TransferTransaction(context),
            new DesignRevisionRetention(new EfRepository<PostDesignRevision>(context), options), TimeProvider.System));
    }

    private async Task SeedSourceAsync()
    {
        await using var context = _database.For("acme");
        var template = DocumentTemplate.Create("Standard", "The usual page", "post.news", 3, DesignViews.Starter, "u1", Now);
        template.MakeDefault(true, Now);
        await new EfRepository<DocumentTemplate>(context).AddAsync(template, Ct);
        await new EfRepository<BlockTemplate>(context).AddAsync(BlockTemplate.Create("Wide", "block.image", ViewKind.Desktop,
            ["image", "caption"], ["credit"], new Dictionary<string, string>(), null, "u1", Now), Ct);
    }

    private static readonly PackResource[] Selection =
    [
        new("contentdesigner.template", "post.news/Standard"),
        new("contentdesigner.block-template", "block.image/desktop/Wide")
    ];

    private async Task<PackExported> ExportAsync()
    {
        var exported = await WithAsync("acme", p => p.ExportAsync(new(Selection), Ct));
        exported.Warnings.ShouldBeEmpty();
        return exported;
    }

    /// <summary>What DynamicFields' part answers for the fields the pack requires.</summary>
    private static IReadOnlyList<PackResource> Fields() =>
    [
        new("dynamicfields.field", "post.news",
            JsonSerializer.SerializeToElement(new { version = 1, title = "News", root = true, values = new[] { "headline" } })),
        new("dynamicfields.field", "block.image",
            JsonSerializer.SerializeToElement(new { version = 1, title = "Image", root = false, values = new[] { "image" } }))
    ];

    private static PackPartRequest Request(PackExported exported, IReadOnlyList<PackResource>? provided = null, bool system = true,
        params string[] replace) =>
        // Through text, as a file would carry it.
        new(JsonSerializer.Deserialize<JsonElement>(exported.Content!.Value.GetRawText()), [], provided ?? Fields(), replace, system);

    private async Task<(int Templates, int Blocks)> CountAsync(string tenant)
    {
        await using var context = _database.For(tenant);
        return (await context.Set<DocumentTemplate>().CountAsync(Ct), await context.Set<BlockTemplate>().CountAsync(Ct));
    }

    private static string Report(IEnumerable<PackItem> items) => string.Join("; ", items.Select(i => $"{i.Key}={i.Action} {i.Detail}"));

    [Fact]
    public async Task AnExportRequiresItsFieldsAndTheDisplaysThatExist()
    {
        await SeedSourceAsync();

        var exported = await ExportAsync();

        exported.Requires.Select(r => $"{r.Type}:{r.Key}").ShouldBe([
            "dynamicfields.field:block.image", "dynamicfields.field:post.news", "dynamicfields.display:block.image/default"]);
        var content = exported.Content.ShouldNotBeNull();
        content.GetProperty("templates")[0].GetProperty("isDefault").GetBoolean().ShouldBeTrue();
        content.GetProperty("blockTemplates")[0].GetProperty("name").GetString().ShouldBe("Wide");
        content.GetRawText().ShouldNotContain("\"displays\"");
    }

    [Fact]
    public async Task ACleanTenantGetsTheTemplatesAndASecondInstallChangesNothing()
    {
        await SeedSourceAsync();
        var exported = await ExportAsync();

        var plan = await WithAsync("globex", p => p.PlanAsync(Request(exported), Ct));
        plan.Items.Count.ShouldBe(2);
        plan.Items.ShouldAllBe(i => i.Action == PackActions.Create && !i.Blocks, Report(plan.Items));
        (await CountAsync("globex")).ShouldBe((0, 0)); // a plan saves nothing

        var done = await WithAsync("globex", p => p.ApplyAsync(Request(exported), Ct));
        done.Items.ShouldAllBe(i => i.Action == PackActions.Create, Report(done.Items));
        done.Undo.ShouldNotBeNull();
        await using (var context = _database.For("globex"))
        {
            var template = (await new EfRepository<DocumentTemplate>(context).ListAsync(new DocumentTemplatesSpec("post.news"), Ct))
                .ShouldHaveSingleItem();
            template.IsDefault.ShouldBeTrue();
            template.KindVersion.ShouldBe(1); // this tenant's version of the kind
            template.CreatedBy.ShouldBe("platform:pack");
        }

        var again = await WithAsync("globex", p => p.ApplyAsync(Request(exported), Ct));
        again.Items.ShouldAllBe(i => i.Action == PackActions.Skip, Report(again.Items));
        again.Undo.ShouldBeNull();

        await WithAsync("globex", async p => { await p.UndoAsync(new(done.Undo!.Value, true), Ct); return true; });
        (await CountAsync("globex")).ShouldBe((0, 0));
    }

    [Fact]
    public async Task ADifferentTemplateIsKeptUnlessReplaced()
    {
        await SeedSourceAsync();
        var exported = await ExportAsync();
        await using (var context = _database.For("globex"))
        {
            await new EfRepository<DocumentTemplate>(context).AddAsync(
                DocumentTemplate.Create("Standard", null, "post.news", 1, DesignViews.Starter with { Amp = DesignViews.Starter.Mobile }, "u1", Now), Ct);
            await new EfRepository<BlockTemplate>(context).AddAsync(BlockTemplate.Create("Wide", "block.image", ViewKind.Desktop,
                ["caption"], [], new Dictionary<string, string>(), null, "u1", Now), Ct);
        }

        var plan = await WithAsync("globex", p => p.PlanAsync(Request(exported), Ct));
        plan.Items.ShouldAllBe(i => i.Action == PackActions.Conflict && i.Replaceable && !i.Blocks, Report(plan.Items));

        var done = await WithAsync("globex", p => p.ApplyAsync(Request(exported, replace: [.. plan.Items.Select(i => i.Id)]), Ct));
        done.Items.ShouldAllBe(i => i.Action == PackActions.Update, Report(done.Items));
        (await CountAsync("globex")).ShouldBe((1, 1));

        var after = await WithAsync("globex", p => p.PlanAsync(Request(exported), Ct));
        after.Items.ShouldAllBe(i => i.Action == PackActions.Skip, Report(after.Items));
    }

    [Fact]
    public async Task AMissingKindOrRightBlocksAndNothingIsSaved()
    {
        await SeedSourceAsync();
        var exported = await ExportAsync();

        var noFields = await WithAsync("globex", p => p.ApplyAsync(Request(exported, provided: []), Ct));
        noFields.Items.ShouldAllBe(i => i.Blocks, Report(noFields.Items));
        (await CountAsync("globex")).ShouldBe((0, 0));

        var culture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo("ar");
            var refused = await WithAsync("globex", p => p.ApplyAsync(Request(exported, system: false), Ct),
                Access(ContentDesignerPermissions.Read));
            refused.Items.ShouldAllBe(i => i.Blocks, Report(refused.Items));
            refused.Items[0].Detail.ShouldNotBeNull().ShouldStartWith("ليس لديك");
            (await CountAsync("globex")).ShouldBe((0, 0));
        }
        finally { CultureInfo.CurrentUICulture = culture; }
    }
}
