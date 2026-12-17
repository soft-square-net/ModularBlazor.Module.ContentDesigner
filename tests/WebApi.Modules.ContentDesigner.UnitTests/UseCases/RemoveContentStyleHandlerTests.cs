using Ardalis.Specification;
using Mediator;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary>
/// A style Content holds for a content while the content's field version no longer defines it. DynamicFields reports it
/// (<c>unknown-style</c>), so Content refuses to send the content for review or to publish the post, and a values save
/// keeps it (<see cref="DroppedStyleValuesSaveTests"/>): the workspace names it, and it is taken out only by a request
/// for that one style.
/// </summary>
public class RemoveContentStyleHandlerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Note = "11111111-1111-1111-1111-111111111111";
    private const string Elsewhere = "99999999-9999-9999-9999-999999999999";
    private const string Node = "n-note";
    private const int Revision = 3;
    private const string Values = """{"text":"Body text","bleed":"a value"}""";
    private const string Held = """{"tone":"calm","bleed":"full","span":{"base":"full","md":"half"}}""";

    private readonly IContentApi _content = Substitute.For<IContentApi>();
    private readonly IFieldsApi _fields = Bench.Fields();
    private readonly ISender _sender = Substitute.For<ISender>();
    private readonly IReadRepository<PostDesign> _designs = Substitute.For<IReadRepository<PostDesign>>();
    private readonly WorkspaceDto _workspace = new(new WorkspacePost(7, "pub-7", "T", "post.news", 2, 4, null), [], null!, [],
        new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>(), null);

    /// <summary>The node Content was asked to save.</summary>
    private JsonElement? _saved;

    public RemoveContentStyleHandlerTests()
    {
        // The field has the style "tone". It had "bleed" and "span" once, and it never had a value "bleed".
        Defines("tone");
        _sender.Send(Arg.Any<GetWorkspaceQuery>(), Arg.Any<CancellationToken>()).Returns(Result<WorkspaceDto>.Success(_workspace));
        _content.When(c => c.EditContentAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>()))
            .Do(call => _saved = call.Arg<JsonElement>().Clone());
        Holds(Held);
    }

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private void Defines(params string[] styles) => Answers(new FieldVersionInfo("block.note", 2, "WebPageElement",
        [new FieldValueInfo("text", "Text", "Text", false, false, null)], [.. styles.Select(key => new FieldStyleInfo(key, ["calm", "loud"], false))]));

    private void Answers(FieldVersionInfo? field) =>
        _fields.GetFieldVersionAsync("block.note", 2, Arg.Any<CancellationToken>()).Returns(Task.FromResult(field));

    /// <summary>What Content has: the note with this style, and the post's translations of its values by language.</summary>
    private void Holds(string style, bool archived = false, int fieldVersion = 2, params (string Language, string Texts)[] translations)
    {
        var node = JsonSerializer.SerializeToElement(new
        {
            nodeId = Node, schemaId = "block.note", schemaVersion = fieldVersion, content = Json(Values), style = Json(style), children = Array.Empty<object>()
        });
        var document = JsonSerializer.SerializeToElement(new
        {
            schemaId = "post.news", schemaVersion = 2, content = new { headline = "H" }, style = new { }, children = new[] { node }
        });
        var post = new ContentPost(7, "pub-7", null, "T", "post.news", 2, 4, document,
            [new PostContentInfo(Note, Node, "block.note", fieldVersion, 0, false, Revision, null, null, "draft")])
        {
            Overlays =
            [
                .. translations.Select(t => new PostOverlay(t.Language, new Dictionary<string, IReadOnlyDictionary<string, OverlayText>>
                {
                    [Node] = Json(t.Texts).EnumerateObject().ToDictionary(p => p.Name, p => new OverlayText(p.Value.Clone(), "h"))
                }))
            ]
        };
        _content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(post);
        _content.GetContentAsync(Note, Arg.Any<CancellationToken>()).Returns(new LibraryContentDetail(
            new LibraryContent(Note, Node, "block.note", fieldVersion, "draft", Revision, null, null, null, DateTimeOffset.UnixEpoch, Archived: archived),
            node, Version: 9));
    }

    private async Task<Result<WorkspaceDto>> Remove(string key, string before = Held, string? culture = null, int revision = Revision) =>
        await new RemoveContentStyleHandler(_content, Bench.Workbench(_fields), _sender)
            .Handle(new RemoveContentStyleCommand(7, Note, key, revision, Json(before), culture), Ct);

    private static string Said(Result<WorkspaceDto> result) =>
        string.Join("; ", result.Errors.Concat(result.ValidationErrors.Select(e => e.ErrorMessage)));

    private void Refused(Result<WorkspaceDto> result, string message)
    {
        result.Status.ShouldBe(ResultStatus.Invalid, Said(result));
        result.ValidationErrors.Select(e => e.ErrorMessage).ShouldBe([message]);
        _saved.ShouldBeNull();
    }

    private void Conflicted(Result<WorkspaceDto> result)
    {
        result.Status.ShouldBe(ResultStatus.Conflict, Said(result));
        result.Errors.ShouldBe(["The content changed in Content since the studio showed it; the post is reloaded. Look at the style again."]);
        _saved.ShouldBeNull();
    }

    // ───────────── the removal ─────────────

    [Fact]
    public async Task A_style_the_field_no_longer_has_is_taken_out_as_one_revision()
    {
        var result = await Remove("bleed");

        result.IsSuccess.ShouldBeTrue(Said(result));
        result.Value.ShouldBe(_workspace);
        await _content.Received(1).EditContentAsync(Note, 9, Arg.Any<JsonElement>(), Arg.Any<CancellationToken>());
        // Only that style: the field's own, the other one it dropped, the value of that name and the rest of the node
        // are as Content had them.
        JsonElement.DeepEquals(_saved!.Value, Json("""
            {"nodeId":"n-note","schemaId":"block.note","schemaVersion":2,"content":{"text":"Body text","bleed":"a value"},"style":{"tone":"calm","span":{"base":"full","md":"half"}},"children":[]}
            """)).ShouldBeTrue(_saved.Value.GetRawText());
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"\"")]
    [InlineData("12.5")]
    [InlineData("false")]
    [InlineData("""{"base":"full","md":"half"}""")]
    [InlineData("{}")]
    public async Task A_dropped_style_of_any_shape_is_taken_out(string held)
    {
        var style = """{"tone":"calm","bleed":HELD}""".Replace("HELD", held);
        Holds(style);

        var result = await Remove("bleed", style);

        result.IsSuccess.ShouldBeTrue(Said(result));
        JsonElement.DeepEquals(_saved!.Value.GetProperty("style"), Json("""{"tone":"calm"}""")).ShouldBeTrue(_saved.Value.GetRawText());
    }

    [Fact]
    public async Task The_last_style_of_a_field_that_has_none_any_more_is_taken_out()
    {
        Defines();
        Holds("""{"bleed":"full"}""");

        var result = await Remove("bleed", """{"bleed":"full"}""");

        result.IsSuccess.ShouldBeTrue(Said(result));
        JsonElement.DeepEquals(_saved!.Value.GetProperty("style"), Json("{}")).ShouldBeTrue(_saved.Value.GetRawText());
    }

    [Fact]
    public async Task The_workspace_is_answered_again_in_the_language_asked_for()
    {
        await Remove("bleed", culture: "ar");

        await _sender.Received(1).Send(new GetWorkspaceQuery(7, "ar"), Arg.Any<CancellationToken>());
    }

    /// <summary>A style has no translations: what the studio shows of it is Content's own, in every language.</summary>
    [Fact]
    public async Task In_a_translation_the_style_is_taken_out_of_the_content_and_the_translations_are_left_alone()
    {
        Holds(Held, translations: ("ar", """{"text":"النص","bleed":"قيمة"}"""));

        var result = await Remove("bleed", culture: "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        JsonElement.DeepEquals(_saved!.Value.GetProperty("content"), Json(Values)).ShouldBeTrue(_saved.Value.GetRawText());
        _saved.Value.GetProperty("style").TryGetProperty("bleed", out _).ShouldBeFalse();
        await _content.DidNotReceiveWithAnyArgs().SetPostTranslationAsync(default, default, default!, default!, default);
    }

    // ───────────── what may not be taken out ─────────────

    [Theory]
    [InlineData("""{"tone":"calm","bleed":"full"}""")]
    [InlineData("""{"bleed":"full"}""")] // the field defines it, whether or not Content holds it
    public async Task A_style_the_field_still_has_is_not_taken_out(string style)
    {
        Holds(style);

        Refused(await Remove("tone", style), "'tone' is a style of 'block.note'. Only a style the field no longer has can be removed this way.");
    }

    [Fact]
    public async Task A_value_of_that_name_does_not_make_the_style_one_of_the_fields()
    {
        Answers(new FieldVersionInfo("block.note", 2, "WebPageElement",
            [new FieldValueInfo("text", "Text", "Text", false, false, null), new FieldValueInfo("bleed", "Bleed", "Text", false, false, null)],
            [new FieldStyleInfo("tone", ["calm", "loud"], false)]));

        var result = await Remove("bleed");

        result.IsSuccess.ShouldBeTrue(Said(result));
        JsonElement.DeepEquals(_saved!.Value.GetProperty("content"), Json(Values)).ShouldBeTrue(_saved.Value.GetRawText());
    }

    [Fact]
    public async Task A_key_that_only_names_a_value_is_not_a_style_to_take_out()
    {
        Holds("""{"tone":"calm"}""");

        Refused(await Remove("bleed", """{"tone":"calm"}"""), "The content holds no style 'bleed'.");
    }

    [Fact]
    public async Task A_key_Content_does_not_hold_is_refused() =>
        Refused(await Remove("shadow"), "The content holds no style 'shadow'.");

    [Fact]
    public async Task A_key_is_taken_as_it_is_written() =>
        Refused(await Remove("Bleed"), "The content holds no style 'Bleed'.");

    [Fact]
    public async Task A_request_that_names_no_style_is_refused()
    {
        Refused(await Remove(""), "Name the style to remove.");
        await _content.DidNotReceiveWithAnyArgs().GetPostAsync(default, default);
    }

    [Fact]
    public async Task What_the_studio_showed_has_to_come_with_the_request()
    {
        Refused(await Remove("bleed", "null"), "The style is a JSON object.");
        await _content.DidNotReceiveWithAnyArgs().GetPostAsync(default, default);
    }

    // ───────────── the checks of a values save ─────────────

    [Theory]
    [InlineData("""{"tone":"calm","bleed":"half","span":{"base":"full","md":"half"}}""")] // the style itself changed since
    [InlineData("""{"tone":"loud","bleed":"full","span":{"base":"full","md":"half"}}""")] // or another one
    [InlineData("""{"tone":"calm","span":{"base":"full","md":"half"}}""")] // or it was not there when the studio read the post
    [InlineData("{}")]
    public async Task A_style_changed_in_Content_since_the_studio_showed_it_is_a_conflict(string before) =>
        Conflicted(await Remove("bleed", before));

    [Fact]
    public async Task A_style_somebody_else_took_out_meanwhile_is_a_conflict()
    {
        Holds("""{"tone":"calm","span":{"base":"full","md":"half"}}""");

        Conflicted(await Remove("bleed"));
    }

    [Fact]
    public async Task A_content_at_another_revision_than_the_studio_showed_is_a_conflict() =>
        Conflicted(await Remove("bleed", revision: Revision - 1));

    [Fact]
    public async Task An_archived_content_is_refused()
    {
        Holds(Held, archived: true);

        Refused(await Remove("bleed"), "That content is archived.");
    }

    [Fact]
    public async Task A_content_of_another_post_is_refused()
    {
        var result = await new RemoveContentStyleHandler(_content, Bench.Workbench(_fields), _sender)
            .Handle(new RemoveContentStyleCommand(7, Elsewhere, "bleed", Revision, Json(Held)), Ct);

        Refused(result, "That content is not in this post.");
    }

    [Fact]
    public async Task A_post_the_caller_may_not_see_is_not_found()
    {
        _content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns((ContentPost?)null);

        (await Remove("bleed")).Status.ShouldBe(ResultStatus.NotFound);
        _saved.ShouldBeNull();
    }

    [Fact]
    public async Task A_content_the_caller_may_not_see_is_not_found()
    {
        _content.GetContentAsync(Note, Arg.Any<CancellationToken>()).Returns((LibraryContentDetail?)null);

        (await Remove("bleed")).Status.ShouldBe(ResultStatus.NotFound);
        _saved.ShouldBeNull();
    }

    [Fact]
    public async Task A_content_whose_field_version_is_not_known_is_left_alone()
    {
        // Nothing can be said to be dropped from a field nobody can read.
        _fields.GetFieldVersionAsync("block.note", 9, Arg.Any<CancellationToken>()).Returns(Task.FromResult<FieldVersionInfo?>(null));
        Holds(Held, fieldVersion: 9);

        Refused(await Remove("bleed"), "The field of this content is not known: edit it in Content.");
    }

    [Fact]
    public async Task A_field_version_that_came_without_its_list_of_styles_takes_nothing_out()
    {
        Answers(new FieldVersionInfo("block.note", 2, "WebPageElement", [new FieldValueInfo("text", "Text", "Text", false, false, null)], [], ListsStyles: false));

        Refused(await Remove("tone"), "The field of this content is not known: edit it in Content.");
    }

    [Theory]
    [InlineData(403, ResultStatus.Forbidden)]
    [InlineData(409, ResultStatus.Conflict)]
    public async Task Content_decides_who_may_and_when(int answer, ResultStatus status)
    {
        _content.EditContentAsync(Note, 9, Arg.Any<JsonElement>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new ExternalApiException("Content", answer, "No."));

        (await Remove("bleed")).Status.ShouldBe(status);
        await _sender.DidNotReceiveWithAnyArgs().Send(Arg.Any<GetWorkspaceQuery>(), Arg.Any<CancellationToken>());
    }

    // ───────────── what the workspace says ─────────────

    private async Task<WorkspaceContent> Shown(string? culture = null)
    {
        var handler = new GetWorkspaceHandler(_designs, _content, Bench.Workbench(_fields, content: _content), Bench.Organization(),
            Bench.Rights(Bench.AllowEverything(Substitute.For<IAccessScopes>()), _content), Bench.Gate());
        var result = await handler.Handle(new GetWorkspaceQuery(7, culture), Ct);
        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors));
        return result.Value.Contents.ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("ar")]
    public async Task The_workspace_names_the_styles_a_contents_field_no_longer_has_as_Content_holds_them(string? culture)
    {
        Holds(Held, translations: ("ar", """{"text":"النص"}"""));

        var dropped = (await Shown(culture)).DroppedStyles.ShouldNotBeNull();

        dropped.Select(d => d.Key).ShouldBe(["bleed", "span"]);
        dropped[0].Value.GetString().ShouldBe("full");
        JsonElement.DeepEquals(dropped[1].Value, Json("""{"base":"full","md":"half"}""")).ShouldBeTrue(dropped[1].Value.GetRawText());
    }

    [Fact]
    public async Task A_value_and_a_style_of_one_name_are_listed_each_in_its_own_list()
    {
        var content = await Shown();

        content.Dropped.ShouldNotBeNull().Select(d => (d.Key, d.Value.GetString())).ShouldBe([("bleed", "a value")]);
        content.DroppedStyles.ShouldNotBeNull().Single(d => d.Key == "bleed").Value.GetString().ShouldBe("full");
    }

    [Theory]
    [InlineData("""{"tone":"calm"}""")]
    [InlineData("""{}""")]
    public async Task A_content_that_holds_only_its_fields_styles_has_none(string style)
    {
        Holds(style);

        (await Shown()).DroppedStyles.ShouldBeNull();
    }

    [Fact]
    public async Task A_field_that_has_no_styles_any_more_dropped_every_style_Content_holds()
    {
        Defines();

        (await Shown()).DroppedStyles.ShouldNotBeNull().Select(d => d.Key).ShouldBe(["tone", "bleed", "span"]);
    }

    [Fact]
    public async Task A_field_version_that_came_without_its_list_of_styles_names_none()
    {
        Answers(new FieldVersionInfo("block.note", 2, "WebPageElement", [new FieldValueInfo("text", "Text", "Text", false, false, null)], [], ListsStyles: false));

        (await Shown()).DroppedStyles.ShouldBeNull();
    }

    [Fact]
    public async Task A_content_whose_field_version_is_not_known_has_none()
    {
        _fields.GetFieldVersionAsync("block.note", 9, Arg.Any<CancellationToken>()).Returns(Task.FromResult<FieldVersionInfo?>(null));
        Holds(Held, fieldVersion: 9);

        (await Shown()).DroppedStyles.ShouldBeNull();
    }
}
