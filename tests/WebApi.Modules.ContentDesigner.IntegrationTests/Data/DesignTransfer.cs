using System.Text.Json;
using System.Text.Json.Nodes;
using Ardalis.Result;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using soft.square.net.ContentDesigner.Rendering;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate.Specifications;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate.Specifications;
using soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Data;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Transfer;

namespace soft.square.net.WebApi.Modules.ContentDesigner.IntegrationTests.Data;

/// <summary>
/// Design files through the real repositories and page renderer: exported from one tenant and imported into a clean one,
/// where the post's contents have other ids, the design renders the same in every view.
/// </summary>
public sealed class DesignTransfer : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);
    private readonly ContentDesignerDatabase _database = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly Dictionary<string, FakeDisplays> _displays = new() { ["acme"] = new(), ["globex"] = new() };

    public void Dispose() => _database.Dispose();

    public DesignTransfer() => _displays["acme"].Here.Add(new("block.image", "card"));

    // ── the other modules ──

    /// <summary>DynamicFields' bundle routes over a set of names.</summary>
    private sealed class FakeDisplays : IDisplaysApi
    {
        public HashSet<DisplayName> Here { get; } = [];
        public List<DisplayName> Deleted { get; } = [];

        public Task<int?> VersionAsync(string field, string key, CancellationToken ct) => Task.FromResult<int?>(null);
        public Task SaveDraftAsync(string field, string key, int version, DisplayDraftSpec draft, CancellationToken ct) => Task.CompletedTask;

        public Task<IReadOnlyList<DisplayInfo>> ListAsync(string field, CancellationToken ct) => Task.FromResult<IReadOnlyList<DisplayInfo>>(
            [.. Here.Where(d => d.Field == field).Select(d => new DisplayInfo(d.Key, new Dictionary<string, string>(), true))]);

        public Task<DisplayExportAnswer> ExportAsync(IReadOnlyList<DisplayName> displays, CancellationToken ct) =>
            Task.FromResult(new DisplayExportAnswer(
                JsonSerializer.SerializeToElement(new
                {
                    format = "dynamicfields.displays",
                    formatVersion = 1,
                    displays = displays.Where(Here.Contains).Select(d => new { field = d.Field, key = d.Key, revision = 1 })
                }),
                [.. displays.Where(d => !Here.Contains(d)).Select(d => new DisplayNotExported(d.Field, d.Key, "not-found"))]));

        public Task<IReadOnlyList<DisplayImportAnswer>> ImportAsync(JsonElement bundle, bool dryRun, IReadOnlyList<DisplayName> replace,
            IReadOnlyList<DisplayVersion> expected, CancellationToken ct)
        {
            var answers = DesignFile.DisplaysOf(bundle).Select(d => Here.Contains(d)
                ? new DisplayImportAnswer(d.Field, d.Key, "same", 1)
                : new DisplayImportAnswer(d.Field, d.Key, "create", dryRun ? -1 : 0, Publish: true)).ToList();
            if (!dryRun) Here.UnionWith(DesignFile.DisplaysOf(bundle));
            return Task.FromResult<IReadOnlyList<DisplayImportAnswer>>(answers);
        }

        public Task DeleteAsync(string field, string key, int version, CancellationToken ct)
        {
            Deleted.Add(new(field, key));
            Here.Remove(new(field, key));
            return Task.CompletedTask;
        }
    }

    private const string Document = """
        {
          "schemaId": "post.news", "schemaVersion": 2,
          "content": { "headline": "Final day", "description": "The last day." }, "style": {},
          "children": [
            { "nodeId": "n-image", "schemaId": "block.image", "schemaVersion": 1,
              "content": { "image": "asset-1", "alt": "The stage", "caption": "The main stage", "credit": "Ali" }, "style": {}, "children": [] },
            { "nodeId": "n-image-2", "schemaId": "block.image", "schemaVersion": 1,
              "content": { "image": "asset-2", "alt": "Crowd", "caption": "The crowd", "credit": "Mona" }, "style": {}, "children": [] }
          ]
        }
        """;

    private static ContentPost Post(string first, string second) => new(7, "pub-7", null, "Final day", "post.news", 2, 3,
        JsonDocument.Parse(Document).RootElement.Clone(),
        [
            new(first, "n-image", "block.image", 1, 0, false, 1, 1, null, "accepted"),
            new(second, "n-image-2", "block.image", 1, 1, false, 1, 1, null, "accepted")
        ]);

    private static IFieldsApi Fields()
    {
        var kind = new FieldVersionInfo("post.news", 2, "NewsArticle",
            [new("headline", "Headline", "Text", true, false, "headline"), new("description", "Summary", "Text", true, false, "description")], []);
        var image = new FieldVersionInfo("block.image", 1, "ImageObject",
            [new("image", "Image", "Asset", true, false, "contentUrl"), new("alt", "Alt", "Text", false, false, null),
             new("caption", "Caption", "Text", false, false, null), new("credit", "Credit", "Text", false, false, null)], []);
        var fields = Substitute.For<IFieldsApi>();
        fields.GetFieldVersionAsync(default!, default, default).ReturnsForAnyArgs(call =>
            Task.FromResult<FieldVersionInfo?>(call.ArgAt<string>(0) == "post.news" ? kind : image));
        fields.ListPostKindsAsync(default).ReturnsForAnyArgs(Task.FromResult<IReadOnlyList<PostKindInfo>>(
            [new("post.news", "News", null, "NewsArticle", "news", 2)]));
        return fields;
    }

    private static IAccessScopes Everything()
    {
        var access = Substitute.For<IAccessScopes>();
        access.UserId.Returns("editor-1");
        access.HasPermissionAsync(default!, default).ReturnsForAnyArgs(Task.FromResult(true));
        access.HasPermissionAsync(default!, default!, default).ReturnsForAnyArgs(Task.FromResult(true));
        return access;
    }

    private static ITenantContext Tenant(string id)
    {
        var tenant = Substitute.For<ITenantContext>();
        tenant.Tenant.Returns(new TenantInfo(id, id, TenantStatus.Active, [], "", ""));
        tenant.TenantId.Returns(id);
        tenant.Required.Returns(new TenantInfo(id, id, TenantStatus.Active, [], "", ""));
        return tenant;
    }

    private DesignImporter Importer(ContentDesignerDbContext context, string tenant, ContentPost post, ITransferTransaction? transaction = null,
        Func<IAccessScopes>? access = null)
    {
        var content = Substitute.For<IContentApi>();
        content.GetPostAsync(default, default).ReturnsForAnyArgs(Task.FromResult<ContentPost?>(post));
        var options = Options.Create(new ContentDesignerOptions());
        var scopes = access?.Invoke() ?? Everything();
        return new DesignImporter(new EfRepository<PostDesign>(context), new EfRepository<DocumentTemplate>(context),
            new EfRepository<BlockTemplate>(context), content, Fields(), _displays[tenant], scopes, new DesignRights(scopes, content, options),
            transaction ?? new TransferTransaction(context),
            new DesignRevisionRetention(new EfRepository<PostDesignRevision>(context), options), TimeProvider.System);
    }

    // ── the source tenant ──

    private static IReadOnlyDictionary<string, string> Tokens(string key, string value) => new Dictionary<string, string> { [key] = value };

    /// <summary>Four views, each arranged and styled its own way.</summary>
    private static DesignViews Views(string first, string second, int block)
    {
        IReadOnlyList<Region> regions = [new("main", RegionKind.Section, Tokens: Tokens("layout", "standard")), new("side", RegionKind.Column, "main", 1)];
        var mobile = new ViewDesign(regions,
        [
            new("prop:headline", "main", 0),
            new("content:" + first, "main", 1, Tokens: Tokens("width", "full"), BlockTemplateId: block, Display: "card",
                Nodes: [new("caption", Tokens("size", "lg"))]),
            new("content:" + second, "side", 0),
            new("body", "main", 2)
        ]);
        var tablet = new ViewDesign(regions,
        [
            new("content:" + first, "main", 0, Span: "6"), new("prop:headline", "main", 1), new("content:" + second, "side", 0, Hidden: true),
            new("body", "main", 2)
        ]);
        var desktop = new ViewDesign(regions,
        [
            new("content:" + second, "main", 0, Tokens: Tokens("align", "center")), new("content:" + first, "side", 0),
            new("prop:headline", "main", 1), new("body", "main", 2)
        ]);
        var amp = new ViewDesign([new("main", RegionKind.Section)], [new("prop:headline", "main", 0), new("content:" + first, "main", 1)]);
        return new DesignViews(mobile, tablet, desktop, amp);
    }

    private async Task<(JsonElement File, DesignViews Views)> ExportAsync()
    {
        await using var context = _database.For("acme");
        var blocks = new EfRepository<BlockTemplate>(context);
        var block = await blocks.AddAsync(BlockTemplate.Create("Credit first", "block.image", ViewKind.Mobile, ["credit", "image", "caption"],
            ["alt"], Tokens("align", "center"), null, "u1", Now), Ct);
        var views = Views("a1", "a2", block.Id);
        var designs = new EfRepository<PostDesign>(context);
        await designs.AddAsync(PostDesign.Create(7, "pub-7", "post.news", 2, views, null, "u1", Now), Ct);

        var content = Substitute.For<IContentApi>();
        content.GetPostAsync(default, default).ReturnsForAnyArgs(Task.FromResult<ContentPost?>(Post("a1", "a2")));
        var result = await new ExportPostDesignHandler(designs, content, blocks, _displays["acme"], TimeProvider.System)
            .Handle(new ExportPostDesignQuery(7), Ct);
        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors));
        result.Value.MissingDisplays.ShouldBeEmpty();
        // As a file would carry it.
        return (JsonDocument.Parse(result.Value.File.GetRawText()).RootElement.Clone(), views);
    }

    private async Task<(string Page, string Amp, string[] Views)> RenderAsync(string tenant, ContentPost post)
    {
        await using var context = _database.For(tenant);
        var design = (await new EfRepository<PostDesign>(context).FirstOrDefaultAsync(new DesignByPostSpec(post.Id), Ct))!;
        var workbench = new DesignWorkbench(Fields(), new EfRepository<BlockTemplate>(context), Options.Create(new ContentDesignerOptions()),
            new PageRenderer(new ServiceCollection().BuildServiceProvider(), NullLoggerFactory.Instance), Tenant("acme"), Substitute.For<ITermsApi>());
        var page = await workbench.RenderDraftAsync(design.Draft, post, amp: false, "en", Ct);
        var amp = await workbench.RenderDraftAsync(design.Draft, post, amp: true, "en", Ct);
        var rendered = await workbench.RenderDesignAsync(design.Draft, Ct);
        string[] views = [JsonSerializer.Serialize(rendered.Mobile), JsonSerializer.Serialize(rendered.Tablet),
            JsonSerializer.Serialize(rendered.Desktop), JsonSerializer.Serialize(rendered.Amp)];
        return (page.Html, amp.Html, views);
    }

    private async Task<DesignImportDto> PreviewAndApplyAsync(string tenant, JsonElement file, ContentPost post, DesignImportTarget target)
    {
        DesignImportDto preview;
        await using (var context = _database.For(tenant))
            preview = (await Importer(context, tenant, post).PreviewAsync(new PreviewImportQuery(file, target), Ct)).Value;
        preview.CanApply.ShouldBeTrue(string.Join("; ", preview.Items.Select(i => i.Detail)));
        await using var apply = _database.For(tenant);
        var result = await Importer(apply, tenant, post).ApplyAsync(new ImportDesignCommand(file, target, preview.Stamp), Ct);
        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors));
        return result.Value;
    }

    // ── the tests ──

    [Fact]
    public async Task ADesignImportedIntoACleanTenantRendersTheSameInAllFourViews()
    {
        var (file, _) = await ExportAsync();
        file.GetProperty("format").GetString().ShouldBe(DesignFile.FormatName);
        file.GetRawText().ShouldNotContain("blockTemplateId"); // no database id leaves the tenant

        var target = Post("b1", "b2");
        var done = await PreviewAndApplyAsync("globex", file, target, new DesignImportTarget(7));

        done.Applied.ShouldBeTrue();
        done.Items.ShouldNotContain(i => i.Action == ImportActions.Unplaced);
        done.Items.ShouldContain(i => i.Area == ImportAreas.BlockTemplate && i.Action == ImportActions.Create);
        done.Items.ShouldContain(i => i.Area == ImportAreas.Display && i.Action == ImportActions.Create);
        _displays["globex"].Here.ShouldContain(new DisplayName("block.image", "card"));
        done.Design!.Draft.Desktop.AllPlacements[0].Part.ShouldBe("content:b2");

        // The stored arrangement of each view too (the renderer does not show node overrides or displays).
        var source = Views("a1", "a2", 0);
        string Stored(ViewDesign view) => JsonSerializer.Serialize(new
        {
            view.InheritsFrom,
            Regions = view.AllRegions,
            Placements = view.AllPlacements.Select(p => p with { BlockTemplateId = null }).OrderBy(p => p.RegionId).ThenBy(p => p.Order)
        }).Replace("a1", "b1").Replace("a2", "b2");
        foreach (var view in ViewKinds.All) Stored(done.Design.Draft[view]).ShouldBe(Stored(source.Checked()[view]), view.ToString());
        done.Design.Draft.Mobile.AllPlacements.Single(p => p.Nodes is { Count: > 0 }).Display.ShouldBe("card");

        var before = await RenderAsync("acme", Post("a1", "a2"));
        var after = await RenderAsync("globex", target);
        // The only difference allowed: the content ids, which are each tenant's own.
        string Normalize(string text) => text.Replace("a1", "b1").Replace("a2", "b2");
        after.Page.ShouldBe(Normalize(before.Page));
        after.Amp.ShouldBe(Normalize(before.Amp));
        for (var i = 0; i < 4; i++) after.Views[i].ShouldBe(Normalize(before.Views[i]), $"view {i}");
        after.Views.Distinct().Count().ShouldBe(4);
    }

    [Fact]
    public async Task ImportingOverADesignAddsADraftRevisionAndLeavesThePublishedOne()
    {
        var (file, _) = await ExportAsync();
        var target = Post("b1", "b2");
        await using (var context = _database.For("globex"))
        {
            var design = PostDesign.Create(7, "pub-7", "post.news", 2, DesignViews.Starter, null, "u1", Now);
            design.Publish(new Dictionary<string, int>(), new Dictionary<string, string>(), "u1", Now);
            await new EfRepository<PostDesign>(context).AddAsync(design, Ct);
        }

        await PreviewAndApplyAsync("globex", file, target, new DesignImportTarget(7));

        await using var read = _database.For("globex");
        var saved = (await new EfRepository<PostDesign>(read).FirstOrDefaultAsync(new DesignByPostSpec(7), Ct))!;
        PostDesign.Same(saved.Published!.Views, DesignViews.Starter.Checked()).ShouldBeTrue();
        var revisions = await new EfRepository<PostDesignRevision>(read).ListAsync(Ct);
        revisions.OrderBy(r => r.Number).Last().Kind.ShouldBe(DesignRevisionKinds.Imported);
    }

    [Fact]
    public async Task AsATemplateTheContentsAreLeftUnplacedAndASecondImportIsTheSameOne()
    {
        var (file, _) = await ExportAsync();
        var post = Post("b1", "b2");

        var first = await PreviewAndApplyAsync("globex", file, post, new DesignImportTarget());

        first.Items.Where(i => i.Action == ImportActions.Unplaced).ShouldNotBeEmpty();
        first.Items.ShouldNotContain(i => i.Area == ImportAreas.BlockTemplate);
        var second = await PreviewAndApplyAsync("globex", file, post, new DesignImportTarget());
        second.TemplateId.ShouldBe(first.TemplateId);
        second.Items.ShouldContain(i => i.Area == ImportAreas.Target && i.Action == ImportActions.Same);
        await using var read = _database.For("globex");
        var template = (await new EfRepository<DocumentTemplate>(read).ListAsync(new DocumentTemplatesSpec("post.news"), Ct)).ShouldHaveSingleItem();
        template.Views.Desktop.AllPlacements.Select(p => p.Part).ShouldBe(["prop:headline", "body"]);
    }

    [Fact]
    public async Task AContentThePostLacksAndAnUnknownPartAreUnplaced()
    {
        var (file, _) = await ExportAsync();
        var node = JsonNode.Parse(file.GetRawText())!;
        node["views"]!["mobile"]!["placements"]!.AsArray().Add(JsonNode.Parse("""{ "part": "widget:poll", "regionId": "main", "order": 9 }"""));
        node["views"]!["mobile"]!["placements"]![0]!["tokens"] = JsonNode.Parse("""{ "sparkle": "yes" }""");
        var changed = JsonSerializer.SerializeToElement(node);
        var post = Post("b1", "b2") with { Contents = [new("b1", "n-image", "block.image", 1, 0, false, 1, 1, null, "accepted")] };

        var done = await PreviewAndApplyAsync("globex", changed, post, new DesignImportTarget(7));

        var left = done.Items.Where(i => i.Action == ImportActions.Unplaced).Select(i => i.Key).ToList();
        left.ShouldContain("widget:poll");
        left.ShouldContain("content:a2");
        left.ShouldContain("prop:headline · sparkle");
        done.Design!.Draft.Mobile.AllPlacements.Select(p => p.Part).ShouldBe(["prop:headline", "content:b1", "body"]);
    }

    /// <summary>The file of <see cref="ExportAsync"/> with an ad slot block placed in the mobile view's main region.</summary>
    private async Task<JsonElement> FileWithAdSlotAsync()
    {
        var (file, _) = await ExportAsync();
        var node = JsonNode.Parse(file.GetRawText())!;
        node["views"]!["mobile"]!["placements"]!.AsArray().Add(JsonNode.Parse(
            """{ "part": "block:ad-slot-1", "regionId": "main", "order": 9, "block": { "template": "ad-slot", "data": { "slot": "top-banner", "kind": "top-banner", "reserve": { "mobile": 100, "desktop": 250 } } } }"""));
        return JsonSerializer.SerializeToElement(node);
    }

    private static IAccessScopes WithoutAdsPlace()
    {
        var access = Everything();
        access.HasPermissionAsync("ads.place", Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(false));
        access.HasPermissionAsync("ads.place", Arg.Any<CancellationToken>()).Returns(Task.FromResult(false));
        return access;
    }

    [Fact]
    public async Task AFileWithAnAdSlotIsRefusedWithoutAdsPlaceAndAppliedWithIt()
    {
        var file = await FileWithAdSlotAsync();
        var post = Post("b1", "b2");
        DesignImportDto preview;
        await using (var context = _database.For("globex"))
            preview = (await Importer(context, "globex", post).PreviewAsync(new PreviewImportQuery(file, new DesignImportTarget(7)), Ct)).Value;

        await using (var refused = _database.For("globex"))
        {
            var result = await Importer(refused, "globex", post, access: WithoutAdsPlace)
                .ApplyAsync(new ImportDesignCommand(file, new DesignImportTarget(7), preview.Stamp), Ct);
            result.Status.ShouldBe(ResultStatus.Forbidden);
            result.Errors.ShouldContain(e => e.Contains("ads.place"));
            (await new EfRepository<PostDesign>(refused).FirstOrDefaultAsync(new DesignByPostSpec(7), Ct)).ShouldBeNull();
        }

        await using var allowed = _database.For("globex");
        var done = await Importer(allowed, "globex", post).ApplyAsync(new ImportDesignCommand(file, new DesignImportTarget(7), preview.Stamp), Ct);
        done.IsSuccess.ShouldBeTrue(string.Join("; ", done.Errors));
        done.Value.Design!.Draft.Mobile.AllPlacements.ShouldContain(p => p.Part == "block:ad-slot-1");
    }

    [Fact]
    public async Task AFileWithoutAdSlotsImportsWithoutAdsPlace()
    {
        var (file, _) = await ExportAsync();
        var post = Post("b1", "b2");
        DesignImportDto preview;
        await using (var context = _database.For("globex"))
            preview = (await Importer(context, "globex", post).PreviewAsync(new PreviewImportQuery(file, new DesignImportTarget(7)), Ct)).Value;

        await using var apply = _database.For("globex");
        var done = await Importer(apply, "globex", post, access: WithoutAdsPlace)
            .ApplyAsync(new ImportDesignCommand(file, new DesignImportTarget(7), preview.Stamp), Ct);

        done.IsSuccess.ShouldBeTrue(string.Join("; ", done.Errors));
    }

    [Fact]
    public async Task AStalePreviewIsRefusedAndAnotherFileKindNeverApplies()
    {
        var (file, _) = await ExportAsync();
        var post = Post("b1", "b2");
        await using var context = _database.For("globex");

        var stale = await Importer(context, "globex", post).ApplyAsync(new ImportDesignCommand(file, new DesignImportTarget(7), "old"), Ct);
        stale.Status.ShouldBe(ResultStatus.Conflict);
        _displays["globex"].Here.ShouldBeEmpty();

        var other = await Importer(context, "globex", post with { Kind = "post.recipe" })
            .PreviewAsync(new PreviewImportQuery(file, new DesignImportTarget(7)), Ct);
        other.Value.CanApply.ShouldBeFalse();

        var newer = JsonNode.Parse(file.GetRawText())!;
        newer["formatVersion"] = DesignFile.CurrentVersion + 1;
        (await Importer(context, "globex", post).PreviewAsync(new PreviewImportQuery(JsonSerializer.SerializeToElement(newer), new(7)), Ct))
            .Status.ShouldBe(ResultStatus.Invalid);
    }

    [Fact]
    public async Task AFileOfFormatOneIsUpgradedToLinkedAndOwnViews()
    {
        var (file, _) = await ExportAsync();
        file.GetProperty("formatVersion").GetInt32().ShouldBe(DesignFile.CurrentVersion);
        // As a file written before the independent views (V1): format 1, views that inherit, no mode or base.
        var old = JsonNode.Parse(file.GetRawText())!;
        old["formatVersion"] = 1;
        foreach (var view in new[] { "mobile", "tablet", "desktop", "amp" })
        {
            var v = old["views"]![view]!.AsObject();
            v.Remove("mode");
            v.Remove("base");
        }
        old["views"]!["tablet"] = JsonNode.Parse("""{ "inheritsFrom": "mobile" }""");

        var done = await PreviewAndApplyAsync("globex", JsonSerializer.SerializeToElement(old), Post("b1", "b2"), new DesignImportTarget(7));

        var draft = done.Design!.Draft;
        draft.Schema.ShouldBe(DesignViews.CurrentSchema);
        draft.Mobile.Mode.ShouldBe(ViewMode.Own);
        draft.Tablet.Mode.ShouldBe(ViewMode.Linked);
        draft.Tablet.Base.ShouldBe(ViewKind.Mobile);
        draft.Desktop.Mode.ShouldBe(ViewMode.Own);
        draft.Desktop.Base.ShouldBe(ViewKind.Mobile);
        draft.Desktop.BaseVersion.ShouldNotBeNullOrEmpty();
        draft.Desktop.AllPlacements[0].Part.ShouldBe("content:b2");
    }

    /// <summary>Runs the saves and then fails, as a database that cannot commit would.</summary>
    private sealed class FailingTransaction(ContentDesignerDbContext context) : ITransferTransaction
    {
        public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken ct) =>
            new TransferTransaction(context).RunAsync<T>(async token =>
            {
                await work(token);
                throw new InvalidOperationException("no commit");
            }, ct);
    }

    [Fact]
    public async Task AFailedSaveKeepsNothingAndRemovesTheDisplaysItCreated()
    {
        var (file, _) = await ExportAsync();
        var post = Post("b1", "b2");
        await using var context = _database.For("globex");
        var preview = (await Importer(context, "globex", post).PreviewAsync(new PreviewImportQuery(file, new(7)), Ct)).Value;

        await Should.ThrowAsync<InvalidOperationException>(async () => await Importer(context, "globex", post, new FailingTransaction(context))
            .ApplyAsync(new ImportDesignCommand(file, new(7), preview.Stamp), Ct));

        await using var read = _database.For("globex");
        (await new EfRepository<PostDesign>(read).ListAsync(Ct)).ShouldBeEmpty();
        (await new EfRepository<BlockTemplate>(read).ListAsync(Ct)).ShouldBeEmpty();
        _displays["globex"].Here.ShouldBeEmpty();
        _displays["globex"].Deleted.ShouldContain(new DisplayName("block.image", "card"));
    }
}
