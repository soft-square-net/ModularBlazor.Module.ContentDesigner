using System.Text.Json.Nodes;
using soft.square.net.DynamicFields.Rendering.Logic;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary>
/// The workspace's two documents: <c>Document</c> is what Content holds (the studio edits it, and a save compares with it),
/// <c>ShownDocument</c> is the same with the fields' value rules applied (the canvas draws it: what readers get).
/// </summary>
public class WorkspaceShownDocumentTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly IReadRepository<PostDesign> _designs = Substitute.For<IReadRepository<PostDesign>>();
    private readonly IContentApi _content = Substitute.For<IContentApi>();

    /// <summary>A post that is free or not: its price and total show only when it is not, the total is price times seats.</summary>
    private static RenderField Event()
    {
        var paid = new ValueCondition([new ValueTest("free", TestOperator.Is, ["false"])]);
        return new RenderField("post.news", 2, "post.news", "NewsArticle",
        [
            new("free", "Free", PropertyKind.Boolean),
            new("price", "Price", PropertyKind.Integer) { Rules = new ValueRules(VisibleWhen: paid) },
            new("seats", "Seats", PropertyKind.Integer),
            new("total", "Total", PropertyKind.Integer) { Rules = new ValueRules(Formula: "price * seats", VisibleWhen: paid) }
        ], CanBeRoot: true);
    }

    private static JsonElement Stored(bool free)
    {
        var document = JsonNode.Parse(Samples.DocumentJson)!;
        document["content"]!["free"] = free;
        document["content"]!["price"] = 150;
        document["content"]!["seats"] = 40;
        document["content"]!["total"] = 1; // stored before the price was set
        return JsonSerializer.SerializeToElement(document);
    }

    private async Task<WorkspaceDto> Workspace(bool free, Func<Task<RenderField?>>? field = null)
    {
        _content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(Samples.Post() with { Document = Stored(free) });
        var fields = Bench.Fields();
        fields.GetRenderFieldAsync("post.news", 2, Arg.Any<CancellationToken>())
            .Returns(_ => field is null ? Task.FromResult<RenderField?>(Event()) : field());
        var handler = new GetWorkspaceHandler(_designs, _content, Bench.Workbench(fields, content: _content), Bench.Organization(),
            Bench.Rights(Bench.AllowEverything(Substitute.For<IAccessScopes>()), _content), Bench.Gate());
        return (await handler.Handle(new GetWorkspaceQuery(7, "ar"), Ct)).Value;
    }

    private static int? Number(JsonElement values, string key) =>
        values.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : null;

    [Fact]
    public async Task TheShownDocumentHasTheComputedTotalAndTheDocumentTheStoredOne()
    {
        var workspace = await Workspace(free: false);

        Number(workspace.ShownDocument.ShouldNotBeNull().Root, "total").ShouldBe(6000);
        Number(workspace.ShownDocument!.Root, "price").ShouldBe(150);
        Number(workspace.Document.Root, "total").ShouldBe(1);
        workspace.ShownDocument.Contents.Select(b => b.Id).ShouldBe(workspace.Document.Contents.Select(b => b.Id));
    }

    [Fact]
    public async Task AHiddenValueIsNotInTheShownDocumentAndStaysInTheDocument()
    {
        var workspace = await Workspace(free: true);

        var shown = workspace.ShownDocument.ShouldNotBeNull().Root;
        Number(shown, "price").ShouldBeNull();
        Number(shown, "total").ShouldBeNull();
        Number(shown, "seats").ShouldBe(40);
        Number(workspace.Document.Root, "price").ShouldBe(150);
        Number(workspace.Document.Root, "total").ShouldBe(1);
    }

    [Fact]
    public async Task AFieldWithoutRulesHasNoShownDocument()
    {
        var workspace = await Workspace(free: true, () => Task.FromResult<RenderField?>(null));

        workspace.ShownDocument.ShouldBeNull();
        Number(workspace.Document.Root, "price").ShouldBe(150);
    }

    [Fact]
    public async Task TheWorkspaceStillOpensWhenDynamicFieldsDoesNotAnswer()
    {
        var workspace = await Workspace(free: true,
            () => Task.FromException<RenderField?>(new ExternalApiException("DynamicFields", null, "Not reachable.")));

        workspace.ShownDocument.ShouldBeNull();
        Number(workspace.Document.Root, "price").ShouldBe(150);
    }
}
