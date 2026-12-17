using System.Globalization;
using System.Net;
using System.Text.Json;
using Ardalis.Result;
using Ardalis.Specification;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using soft.square.net.ContentDesigner.Rendering;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.Infrastructure.Http;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.IntegrationTests.Http;

/// <summary>
/// Text edited in place on the studio's canvas, on fields with DynamicFields' value rules. The field versions are read
/// as DynamicFields answers them (a value's rules are its <c>rules</c>), so these go from that answer to whether Content
/// is asked to save: a calculated value and a value whose <c>enabledWhen</c> does not hold are never typed over.
/// </summary>
public class FieldRulesTextEditTests
{
    private const string Heading = "11111111-1111-1111-1111-111111111111";
    private const string Shout = "22222222-2222-2222-2222-222222222222";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string NewsKind = """
        {"field":{"key":"post.news","version":2,"schemaType":"NewsArticle","properties":[
          {"key":"headline","label":"Headline","kind":"Text","required":true},
          {"key":"author","label":"Author","kind":"Text"},
          {"key":"byline","label":"Byline","kind":"Text","rules":{"formula":"concat(\"By \", author)"}},
          {"key":"breaking","label":"Breaking","kind":"Boolean"},
          {"key":"kicker","label":"Kicker","kind":"Text",
           "rules":{"enabledWhen":{"match":"All","tests":[{"key":"breaking","op":"Is","to":["true"]}]}}}
        ]}}
        """;

    private const string HeadingBlock = """
        {"field":{"key":"block.heading","version":1,"schemaType":"WebPageElement","properties":[
          {"key":"own","label":"Own heading","kind":"Boolean"},
          {"key":"text","label":"Heading","kind":"Text",
           "rules":{"enabledWhen":{"match":"All","tests":[{"key":"own","op":"Is","to":["true"]}]}}}
        ]}}
        """;

    private const string TextBlock = """
        {"field":{"key":"block.text","version":1,"schemaType":"WebPageElement","properties":[
          {"key":"name","label":"Name","kind":"Text"},
          {"key":"text","label":"Line","kind":"Text","rules":{"formula":"upper(name)"}}
        ]}}
        """;

    /// <summary>DynamicFields' <c>GET /fields/{key}/versions/{n}</c>, answering with the fields above.</summary>
    private sealed class DynamicFields : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.RequestUri!.AbsolutePath switch
            {
                "/api/dynamicfields/fields/post.news/versions/2" => NewsKind,
                "/api/dynamicfields/fields/block.heading/versions/1" => HeadingBlock,
                "/api/dynamicfields/fields/block.text/versions/1" => TextBlock,
                _ => null
            };
            return Task.FromResult(body is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
        }
    }

    private readonly IContentApi _content = Substitute.For<IContentApi>();
    private readonly ISender _sender = Substitute.For<ISender>();

    public FieldRulesTextEditTests()
    {
        _sender.Send(Arg.Any<GetWorkspaceQuery>(), Arg.Any<CancellationToken>()).Returns(Result<WorkspaceDto>.Success(
            new WorkspaceDto(new WorkspacePost(7, "pub-7", "T", "post.news", 2, 4, null), [], null!, [],
                new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>(), null)));
        Holds(breaking: false, ownHeading: false);
    }

    /// <summary>What Content has: the post's own values, a heading content and a text content.</summary>
    private void Holds(bool breaking, bool ownHeading)
    {
        var document = JsonSerializer.SerializeToElement(new
        {
            schemaId = "post.news", schemaVersion = 2,
            content = new { headline = "Old headline", author = "Mona", byline = "By Mona", breaking, kicker = "Old kicker" },
            style = new { },
            children = Array.Empty<object>()
        });
        _content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(new ContentPost(7, "pub-7", null, "T", "post.news", 2, 4, document,
        [
            new PostContentInfo(Heading, "n-h", "block.heading", 1, 0, false, 3, null, null, "draft"),
            new PostContentInfo(Shout, "n-s", "block.text", 1, 1, false, 1, null, null, "draft")
        ]));
        _content.GetContentAsync(Heading, Arg.Any<CancellationToken>())
            .Returns(Detail(Heading, "n-h", "block.heading", new { own = ownHeading, text = "Old heading" }));
        _content.GetContentAsync(Shout, Arg.Any<CancellationToken>())
            .Returns(Detail(Shout, "n-s", "block.text", new { name = "mona", text = "MONA" }));
    }

    private static LibraryContentDetail Detail(string id, string nodeId, string field, object values) => new(
        new LibraryContent(id, nodeId, field, 1, "draft", 3, null, null, null, DateTimeOffset.UnixEpoch),
        JsonSerializer.SerializeToElement(new { nodeId, schemaId = field, schemaVersion = 1, content = values, style = new { }, children = Array.Empty<object>() }),
        Version: 9);

    /// <summary>The handler over DynamicFields' real client, so the rules come the way they do in the module.</summary>
    private EditTextHandler Handler()
    {
        var fields = new DynamicFields();
        var options = Options.Create(new ContentDesignerOptions { ApiBaseUrl = "http://gateway" });
        var gateway = new Gateway(fields.CreateClient("gateway"), new HttpContextAccessor { HttpContext = new DefaultHttpContext() },
            Substitute.For<ITenantContext>(), new ServiceTokenSource(fields, options), options);
        var api = new FieldsApi(gateway, new MemoryCache(new MemoryCacheOptions()), Substitute.For<ITenantContext>());
        var workbench = new DesignWorkbench(api, Substitute.For<IReadRepository<BlockTemplate>>(), options,
            new PageRenderer(new ServiceCollection().BuildServiceProvider(), NullLoggerFactory.Instance),
            Substitute.For<ITenantContext>(), Substitute.For<ITermsApi>());
        return new EditTextHandler(_content, workbench, _sender);
    }

    private static string Said(Result<WorkspaceDto> result) =>
        string.Join("; ", result.Errors.Concat(result.ValidationErrors.Select(e => e.ErrorMessage)));

    [Fact]
    public async Task A_calculated_value_of_the_post_is_not_typed_over()
    {
        var result = await Handler().Handle(new EditTextCommand(7, "prop:byline", null, "By somebody else", "By Mona"), Ct);

        result.Status.ShouldBe(ResultStatus.Invalid, Said(result));
        Said(result).ShouldContain("'Byline' is calculated");
        await _content.DidNotReceiveWithAnyArgs().SetPostRootAsync(default, default, default, default, default, default);
    }

    [Fact]
    public async Task A_calculated_value_of_a_content_is_not_typed_over()
    {
        var result = await Handler().Handle(new EditTextCommand(7, "content:" + Shout, "text", "something else", "MONA"), Ct);

        result.Status.ShouldBe(ResultStatus.Invalid, Said(result));
        Said(result).ShouldContain("'Line' is calculated");
        await _content.DidNotReceiveWithAnyArgs().EditContentAsync(default!, default, default, default);
    }

    [Fact]
    public async Task A_value_of_the_post_is_not_changed_while_its_condition_does_not_hold()
    {
        var result = await Handler().Handle(new EditTextCommand(7, "prop:kicker", null, "New kicker", "Old kicker"), Ct);

        result.Status.ShouldBe(ResultStatus.Invalid, Said(result));
        Said(result).ShouldContain("'Kicker' is locked");
        await _content.DidNotReceiveWithAnyArgs().SetPostRootAsync(default, default, default, default, default, default);
    }

    [Fact]
    public async Task A_value_of_a_content_is_not_changed_while_its_condition_does_not_hold()
    {
        var result = await Handler().Handle(new EditTextCommand(7, "content:" + Heading, "text", "New heading", "Old heading"), Ct);

        result.Status.ShouldBe(ResultStatus.Invalid, Said(result));
        Said(result).ShouldContain("'Heading' is locked");
        await _content.DidNotReceiveWithAnyArgs().EditContentAsync(default!, default, default, default);
    }

    [Fact]
    public async Task A_value_of_the_post_is_edited_once_its_condition_holds()
    {
        Holds(breaking: true, ownHeading: false);

        var result = await Handler().Handle(new EditTextCommand(7, "prop:kicker", null, "New kicker", "Old kicker"), Ct);

        result.IsSuccess.ShouldBeTrue(Said(result));
        await _content.Received().SetPostRootAsync(7, 4, 2,
            Arg.Is<JsonElement>(v => v.GetProperty("kicker").GetString() == "New kicker"), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_value_of_a_content_is_edited_once_its_condition_holds()
    {
        Holds(breaking: false, ownHeading: true);

        var result = await Handler().Handle(new EditTextCommand(7, "content:" + Heading, "text", "New heading", "Old heading"), Ct);

        result.IsSuccess.ShouldBeTrue(Said(result));
        await _content.Received().EditContentAsync(Heading, 9,
            Arg.Is<JsonElement>(v => v.GetProperty("content").GetProperty("text").GetString() == "New heading"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_translation_of_a_locked_value_is_not_typed_either()
    {
        var post = (await _content.GetPostAsync(7, Ct))!;
        var arabic = new PostOverlay("ar", new Dictionary<string, IReadOnlyDictionary<string, OverlayText>>
        {
            [PostLanguages.RootId] = new Dictionary<string, OverlayText> { ["kicker"] = new(JsonSerializer.SerializeToElement("عاجل"), "h") }
        });
        _content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(post with { Overlays = [arabic] });

        var result = await Handler().Handle(new EditTextCommand(7, "prop:kicker", null, "هام", "عاجل", "ar"), Ct);

        result.Status.ShouldBe(ResultStatus.Invalid, Said(result));
        Said(result).ShouldContain("'Kicker' is locked");
        await _content.DidNotReceiveWithAnyArgs().SetPostTranslationAsync(default, default, default!, default!, default);
    }

    [Theory]
    [InlineData("prop:byline", "«Byline» تُحسب من قيم أخرى: لا يمكن كتابتها.")]
    [InlineData("prop:kicker", "«Kicker» مقفلة حتى يتحقق شرطها.")]
    public async Task The_refusal_is_in_the_callers_language(string part, string message)
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo("ar");
            Said(await Handler().Handle(new EditTextCommand(7, part, null, "x", null), Ct)).ShouldBe(message);
        }
        finally { CultureInfo.CurrentUICulture = before; }
    }

    [Fact]
    public async Task A_value_without_rules_is_edited_as_before()
    {
        var result = await Handler().Handle(new EditTextCommand(7, "prop:headline", null, "New headline", "Old headline"), Ct);

        result.IsSuccess.ShouldBeTrue(Said(result));
    }
}
