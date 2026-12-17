using Mediator;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary>
/// A values save that carries a style, from a studio that may still show the style the content had before somebody
/// changed it. DynamicFields' editor answers with the styles the field has that are set, and the save takes its answer as
/// those, so the studio says which style it showed: a style the field has that Content holds another way by now is a
/// conflict, as a value is. A style the field no longer has is not compared: a save keeps those as Content holds them, and
/// goes on without one that somebody removed.
/// </summary>
public class ChangedStyleValuesSaveTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Note = "11111111-1111-1111-1111-111111111111";
    private const string Node = "n-note";
    private const string Values = """{"text":"Body"}""";
    private const string Typed = """{"text":"New body"}""";

    /// <summary>The style the studio shows. The field has "tone" and "width". It had "bleed" once, which Content still holds.</summary>
    private const string Shown = """{"tone":"calm","bleed":"full"}""";

    /// <summary>What DynamicFields' editor answers when no style was chosen in it: the field's styles that are set.</summary>
    private const string Answered = """{"tone":"calm"}""";

    /// <summary>The content's style after somebody else set the tone to loud.</summary>
    private const string Louder = """{"tone":"loud","bleed":"full"}""";

    private readonly IContentApi _content = Substitute.For<IContentApi>();
    private readonly IFieldsApi _fields = Bench.Fields();
    private readonly ISender _sender = Substitute.For<ISender>();

    /// <summary>The node Content was asked to save, and the Arabic texts it was asked to save for it.</summary>
    private JsonElement? _saved;
    private IReadOnlyDictionary<string, OverlayText>? _arabic;

    public ChangedStyleValuesSaveTests()
    {
        Defines();
        _sender.Send(Arg.Any<GetWorkspaceQuery>(), Arg.Any<CancellationToken>()).Returns(Result<WorkspaceDto>.Success(
            new WorkspaceDto(new WorkspacePost(7, "pub-7", "T", "post.news", 2, 4, null), [], null!, [],
                new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>(), null)));
        _content.When(c => c.EditContentAsync(Note, Arg.Any<int>(), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>()))
            .Do(call => _saved = call.Arg<JsonElement>().Clone());
        _content.When(c => c.SetPostTranslationAsync(7, Arg.Any<int>(), "ar",
                Arg.Any<IReadOnlyDictionary<string, IReadOnlyDictionary<string, OverlayText>>>(), Arg.Any<CancellationToken>()))
            .Do(call => _arabic = call.Arg<IReadOnlyDictionary<string, IReadOnlyDictionary<string, OverlayText>>>().GetValueOrDefault(Node));
        Holds(Shown);
    }

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static void Same(JsonElement actual, string expected) =>
        JsonElement.DeepEquals(actual, Json(expected)).ShouldBeTrue(actual.GetRawText());

    private void Defines(bool listsStyles = true) =>
        _fields.GetFieldVersionAsync("block.note", 2, Arg.Any<CancellationToken>()).Returns(Task.FromResult<FieldVersionInfo?>(
            new FieldVersionInfo("block.note", 2, "WebPageElement", [new FieldValueInfo("text", "text", "Text", false, false, null)],
                listsStyles ? [new FieldStyleInfo("tone", ["calm", "loud"], true), new FieldStyleInfo("width", ["narrow", "wide"], true)] : [],
                ListsStyles: listsStyles)));

    /// <summary>What Content has: the note with this style (null: with none at all), and its Arabic text when given.</summary>
    private void Holds(string? style, string? arabic = null)
    {
        var members = new Dictionary<string, object>
        {
            ["nodeId"] = Node, ["schemaId"] = "block.note", ["schemaVersion"] = 2, ["content"] = Json(Values), ["children"] = Array.Empty<object>()
        };
        if (style is not null) members["style"] = Json(style);
        var node = JsonSerializer.SerializeToElement(members);
        var document = JsonSerializer.SerializeToElement(new
        {
            schemaId = "post.news", schemaVersion = 2, content = new { headline = "H" }, style = new { }, children = new[] { node }
        });
        var post = new ContentPost(7, "pub-7", null, "T", "post.news", 2, 4, document,
            [new PostContentInfo(Note, Node, "block.note", 2, 0, false, 3, null, null, "draft")]);
        if (arabic is not null)
            post = post with
            {
                Overlays = [new PostOverlay("ar", new Dictionary<string, IReadOnlyDictionary<string, OverlayText>>
                {
                    [Node] = new Dictionary<string, OverlayText> { ["text"] = new(JsonSerializer.SerializeToElement(arabic), "h") }
                })]
            };
        _content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(post);
        _content.GetContentAsync(Note, Arg.Any<CancellationToken>()).Returns(new LibraryContentDetail(
            new LibraryContent(Note, Node, "block.note", 2, "draft", 3, null, null, null, DateTimeOffset.UnixEpoch), node, Version: 9));
    }

    /// <summary>
    /// A values save as the studio sends it: the values and the ones it showed, and the style its editor answered and the
    /// one it showed (null for either that is not sent).
    /// </summary>
    private ValueTask<Result<WorkspaceDto>> Save(string? style, string? shown, string values = Typed, string before = Values, string? culture = null) =>
        new EditContentValuesHandler(_content, Bench.Workbench(_fields), _sender)
            .Handle(new EditContentValuesCommand(7, Note, Json(values), Json(before), culture,
                style is null ? null : Json(style), shown is null ? null : Json(shown)), Ct);

    private static string Why(Result<WorkspaceDto> result) =>
        string.Join("; ", result.Errors.Concat(result.ValidationErrors.Select(e => e.ErrorMessage)));

    private async Task NothingWasSaved()
    {
        await _content.DidNotReceiveWithAnyArgs().EditContentAsync(default!, default, default, default);
        await _content.DidNotReceiveWithAnyArgs().SetPostTranslationAsync(default, default, default!, default!, default);
    }

    private async Task IsAConflict(ValueTask<Result<WorkspaceDto>> save)
    {
        var result = await save;
        result.Status.ShouldBe(ResultStatus.Conflict, Why(result));
        await NothingWasSaved();
    }

    /// <summary>The save goes through, and Content is asked to store the typed text with this style.</summary>
    private async Task IsSavedWith(string style, ValueTask<Result<WorkspaceDto>> save)
    {
        var result = await save;
        result.IsSuccess.ShouldBeTrue(Why(result));
        var node = _saved.ShouldNotBeNull();
        Same(node.GetProperty("content"), Typed);
        Same(node.GetProperty("style"), style);
    }

    // ───────────── a style the field has, changed by somebody else ─────────────

    [Theory]
    [InlineData(Louder)] // set to something else
    [InlineData("""{"bleed":"full"}""")] // taken out
    [InlineData("""{"tone":{"base":"calm","md":"loud"},"bleed":"full"}""")] // set for a screen size as well
    [InlineData("""{"tone":"calm","width":"wide","bleed":"full"}""")] // another one set, which the answer would clear
    [InlineData("""{"tone":"loud"}""")] // set to something else, by somebody who removed a dropped one too
    public async Task A_style_the_field_has_that_somebody_changed_is_not_saved_over(string held)
    {
        Holds(held);

        await IsAConflict(Save(Answered, Shown));
    }

    [Fact]
    public async Task Nor_by_a_save_that_changes_no_value()
    {
        Holds(Louder);

        await IsAConflict(Save(Answered, Shown, values: Values));
    }

    [Fact]
    public async Task Nor_by_a_style_chosen_in_the_editor()
    {
        Holds(Louder);

        await IsAConflict(Save("""{"tone":"calm","width":"narrow"}""", Shown));
    }

    [Fact]
    public async Task Nor_by_an_answer_without_any_style()
    {
        Holds(Louder);

        await IsAConflict(Save("{}", Shown));
    }

    [Fact]
    public async Task Nor_when_the_studio_showed_no_style()
    {
        Holds("""{"tone":"loud"}""");

        await IsAConflict(Save("{}", "{}"));
    }

    /// <summary>A style has no translations: in Arabic too it is the content's own, and no text is translated either.</summary>
    [Fact]
    public async Task Nor_in_a_translation()
    {
        Holds(Louder, arabic: "النص");

        await IsAConflict(Save(Answered, Shown, values: """{"text":"نص جديد"}""", before: """{"text":"النص"}""", culture: "ar"));
    }

    // ───────────── what is no conflict ─────────────

    [Fact]
    public async Task A_style_that_is_as_the_studio_showed_it_is_changed_as_sent() =>
        await IsSavedWith(Louder, Save("""{"tone":"loud"}""", Shown));

    [Theory]
    [InlineData("""{"tone":"calm"}""")] // removed
    [InlineData("""{"tone":"calm","bleed":"half"}""")] // changed
    [InlineData("""{"tone":"calm","bleed":"full","shadow":"deep"}""")] // another one came
    public async Task A_style_the_field_no_longer_has_is_not_compared(string held)
    {
        Holds(held);

        await IsSavedWith(held, Save(Answered, Shown));
    }

    /// <summary>A field's own dialog may answer with the whole style it was given, the styles the field no longer has included.</summary>
    [Theory]
    [InlineData("""{"tone":"calm"}""")]
    [InlineData("""{"tone":"calm","shadow":"deep"}""")] // another one it no longer has is still held
    public async Task Nor_does_one_that_somebody_removed_come_back_with_an_answer_that_still_carries_it(string held)
    {
        Holds(held);

        await IsSavedWith(held, Save(Shown, Shown));
    }

    [Fact]
    public async Task The_order_a_style_is_written_in_is_no_change()
    {
        Holds("""{"width":{"md":"wide","base":"narrow"},"bleed":"full","tone":"calm"}""");

        await IsSavedWith(Shown, Save(Answered, """{"tone":"calm","bleed":"full","width":{"base":"narrow","md":"wide"}}"""));
    }

    [Theory]
    [InlineData(null)] // no style at all
    [InlineData("{}")]
    [InlineData("""{"tone":null}""")]
    public async Task A_content_with_no_style_set_is_as_a_studio_shows_it_that_shows_none(string? held)
    {
        Holds(held);

        await IsSavedWith(Answered, Save(Answered, "{}"));
    }

    [Theory]
    [InlineData(null)] // the field is not there: an older studio, or another client
    [InlineData("null")]
    public async Task A_save_that_does_not_say_which_style_was_shown_is_not_compared(string? shown)
    {
        Holds(Louder);

        await IsSavedWith(Shown, Save(Answered, shown));
    }

    [Fact]
    public async Task A_save_that_sends_no_style_leaves_the_changed_one_as_it_is()
    {
        Holds(Louder);

        await IsSavedWith(Louder, Save(style: null, Shown));
    }

    /// <summary>Without the field's list of styles a save leaves the whole style as Content has it: nothing is at stake.</summary>
    [Fact]
    public async Task Without_the_fields_list_of_styles_nothing_is_compared()
    {
        Defines(listsStyles: false);
        Holds(Louder);

        await IsSavedWith(Louder, Save(Answered, Shown));
    }

    [Theory]
    [InlineData("\"calm\"")]
    [InlineData("[]")]
    public async Task The_style_that_was_shown_is_a_JSON_object(string shown)
    {
        var result = await Save(Answered, shown);

        result.Status.ShouldBe(ResultStatus.Invalid, Why(result));
        result.ValidationErrors.ShouldHaveSingleItem().Identifier.ShouldBe(nameof(EditContentValuesCommand.StyleBefore));
        await NothingWasSaved();
    }
}
