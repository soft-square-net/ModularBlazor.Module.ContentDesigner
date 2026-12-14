using Mediator;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary>A content's values edited in the studio's Properties panel, and a content removed from the post.</summary>
public class ContentValuesHandlerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Heading = "11111111-1111-1111-1111-111111111111";
    private const string Elsewhere = "99999999-9999-9999-9999-999999999999";

    private readonly IContentApi _content = Substitute.For<IContentApi>();
    private readonly ISender _sender = Substitute.For<ISender>();
    private readonly WorkspaceDto _workspace = new(new WorkspacePost(7, "pub-7", "T", "post.news", 2, 4, null), [], null!, [],
        new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>(), null);

    public ContentValuesHandlerTests()
    {
        var document = JsonSerializer.SerializeToElement(new
        {
            schemaId = "post.news", schemaVersion = 2, content = new { headline = "H" }, style = new { }, children = Array.Empty<object>()
        });
        _content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(new ContentPost(7, "pub-7", null, "T", "post.news", 2, 4, document,
            [new PostContentInfo(Heading, "n-h", "block.heading", 1, 0, false, 3, null, null, "draft")]));
        _content.GetContentAsync(Heading, Arg.Any<CancellationToken>()).Returns(new LibraryContentDetail(
            new LibraryContent(Heading, "n-h", "block.heading", 1, "draft", 3, null, null, null, DateTimeOffset.UnixEpoch),
            JsonSerializer.SerializeToElement(new
            {
                nodeId = "n-h", postKind = "post.news", schemaId = "block.heading", schemaVersion = 1,
                content = new { text = "Old", note = "kept" }, style = new { level = "h3" }, children = Array.Empty<object>()
            }),
            Version: 9));
        _sender.Send(Arg.Any<GetWorkspaceQuery>(), Arg.Any<CancellationToken>()).Returns(Result<WorkspaceDto>.Success(_workspace));
    }

    private EditContentValuesHandler Edit() => new(_content, Bench.Workbench(), _sender);

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    [Fact]
    public async Task The_values_are_saved_as_one_revision_with_the_nodes_style_kept()
    {
        var result = await Edit().Handle(new EditContentValuesCommand(7, Heading, Json(new { text = "New", note = "kept" }), Json(new { text = "Old", note = "kept" })), Ct);

        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors));
        result.Value.ShouldBe(_workspace);
        await _content.Received(1).EditContentAsync(Heading, 9, Arg.Is<JsonElement>(n =>
            n.GetProperty("content").GetProperty("text").GetString() == "New"
            && n.GetProperty("content").GetProperty("note").GetString() == "kept"
            && n.GetProperty("style").GetProperty("level").GetString() == "h3"
            && n.GetProperty("nodeId").GetString() == "n-h"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task In_a_translated_language_a_changed_text_goes_to_the_translation_only()
    {
        var post = (await _content.GetPostAsync(7, Ct))!;
        _content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(post with
        {
            Overlays = [new PostOverlay("ar", new Dictionary<string, IReadOnlyDictionary<string, OverlayText>>
            {
                ["n-h"] = new Dictionary<string, OverlayText> { ["text"] = new(Json("قديم"), "h") }
            })]
        });

        var result = await Edit().Handle(new EditContentValuesCommand(7, Heading, Json(new { text = "جديد", note = "kept" }),
            Json(new { text = "قديم", note = "kept" }), "ar"), Ct);

        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors));
        await _content.DidNotReceiveWithAnyArgs().EditContentAsync(default!, default, default, default);
        await _content.Received(1).SetPostTranslationAsync(7, 4, "ar",
            Arg.Is<IReadOnlyDictionary<string, IReadOnlyDictionary<string, OverlayText>>>(n => n["n-h"]["text"].Value.GetString() == "جديد"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_editors_style_replaces_the_nodes_when_sent()
    {
        var result = await Edit().Handle(new EditContentValuesCommand(7, Heading, Json(new { text = "Old", note = "kept" }), null, null, Json(new { level = "h4" })), Ct);

        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors));
        await _content.Received(1).EditContentAsync(Heading, 9, Arg.Is<JsonElement>(n =>
            n.GetProperty("style").GetProperty("level").GetString() == "h4"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Values_changed_in_Content_meanwhile_are_a_conflict()
    {
        var result = await Edit().Handle(new EditContentValuesCommand(7, Heading, Json(new { text = "Mine" }), Json(new { text = "What I saw" })), Ct);

        result.Status.ShouldBe(ResultStatus.Conflict);
        await _content.DidNotReceiveWithAnyArgs().EditContentAsync(default!, default, default, default);
    }

    [Fact]
    public async Task A_new_key_the_field_does_not_have_is_refused()
    {
        var result = await Edit().Handle(new EditContentValuesCommand(7, Heading, Json(new { text = "New", colour = "red" }), null), Ct);

        result.Status.ShouldBe(ResultStatus.Invalid);
        await _content.DidNotReceiveWithAnyArgs().EditContentAsync(default!, default, default, default);
    }

    [Fact]
    public async Task A_content_of_another_post_is_refused()
    {
        var result = await Edit().Handle(new EditContentValuesCommand(7, Elsewhere, Json(new { text = "New" }), null), Ct);

        result.Status.ShouldBe(ResultStatus.Invalid);
    }

    [Fact]
    public async Task Values_that_are_not_an_object_are_refused()
    {
        var result = await Edit().Handle(new EditContentValuesCommand(7, Heading, Json(new[] { "x" }), null), Ct);

        result.Status.ShouldBe(ResultStatus.Invalid);
        await _content.DidNotReceiveWithAnyArgs().GetPostAsync(default, default);
    }

    [Fact]
    public async Task Removing_a_content_detaches_it_at_the_posts_version()
    {
        var handler = new DetachContentHandler(_content, _sender, Bench.Rights(Bench.AllowEverything(Substitute.For<IAccessScopes>()), _content));

        var result = await handler.Handle(new DetachContentCommand(7, 4, Heading), Ct);

        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors));
        await _content.Received(1).DetachContentAsync(7, 4, Heading, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Removing_needs_the_arrange_right()
    {
        var handler = new DetachContentHandler(_content, _sender, Bench.Rights(Bench.Grants(), _content));

        var result = await handler.Handle(new DetachContentCommand(7, 4, Heading), Ct);

        result.IsSuccess.ShouldBeFalse();
        await _content.DidNotReceiveWithAnyArgs().DetachContentAsync(default, default, default!, default);
    }

    [Fact]
    public async Task Removing_a_content_not_in_the_post_is_refused()
    {
        var handler = new DetachContentHandler(_content, _sender, Bench.Rights(Bench.AllowEverything(Substitute.For<IAccessScopes>()), _content));

        var result = await handler.Handle(new DetachContentCommand(7, 4, Elsewhere), Ct);

        result.Status.ShouldBe(ResultStatus.Invalid);
        await _content.DidNotReceiveWithAnyArgs().DetachContentAsync(default, default, default!, default);
    }
}
