using Mediator;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary>
/// A values save from a studio that still shows a value the content's field no longer has, after somebody took that value
/// out of the content. The studio's form sends such a value back as it shows it, so the save names a value that neither
/// the field nor Content has now. That is somebody else's change like any other: a conflict, which the studio answers by
/// reading the post again. A value the studio did not show stays refused for what it is.
/// </summary>
public class RemovedValueValuesSaveTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Note = "11111111-1111-1111-1111-111111111111";
    private const string Node = "n-note";

    private readonly IContentApi _content = Substitute.For<IContentApi>();
    private readonly IFieldsApi _fields = Bench.Fields();
    private readonly ISender _sender = Substitute.For<ISender>();

    /// <summary>The node Content was asked to save.</summary>
    private JsonElement? _saved;

    public RemovedValueValuesSaveTests()
    {
        // The field has "text". It had "kicker" and "byline" once: Content still holds the byline, and somebody has taken
        // the kicker out, with its Arabic text.
        _fields.GetFieldVersionAsync("block.note", 2, Arg.Any<CancellationToken>()).Returns(Task.FromResult<FieldVersionInfo?>(
            new FieldVersionInfo("block.note", 2, "WebPageElement", [new FieldValueInfo("text", "text", "Text", false, false, null)], [])));
        _sender.Send(Arg.Any<GetWorkspaceQuery>(), Arg.Any<CancellationToken>()).Returns(Result<WorkspaceDto>.Success(
            new WorkspaceDto(new WorkspacePost(7, "pub-7", "T", "post.news", 2, 4, null), [], null!, [],
                new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>(), null)));
        var node = JsonSerializer.SerializeToElement(new
        {
            nodeId = Node, schemaId = "block.note", schemaVersion = 2, content = new { text = "Body text", byline = "Mona" },
            style = new { }, children = Array.Empty<object>()
        });
        var document = JsonSerializer.SerializeToElement(new
        {
            schemaId = "post.news", schemaVersion = 2, content = new { headline = "H" }, style = new { }, children = new[] { node }
        });
        _content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(new ContentPost(7, "pub-7", null, "T", "post.news", 2, 4, document,
            [new PostContentInfo(Note, Node, "block.note", 2, 0, false, 4, null, null, "draft")])
        {
            Overlays = [new PostOverlay("ar", new Dictionary<string, IReadOnlyDictionary<string, OverlayText>>
            {
                [Node] = new Dictionary<string, OverlayText> { ["text"] = new(JsonSerializer.SerializeToElement("النص"), "h") }
            })]
        });
        _content.GetContentAsync(Note, Arg.Any<CancellationToken>()).Returns(new LibraryContentDetail(
            new LibraryContent(Note, Node, "block.note", 2, "draft", 4, null, null, null, DateTimeOffset.UnixEpoch), node, Version: 9));
        _content.When(c => c.EditContentAsync(Note, Arg.Any<int>(), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>()))
            .Do(call => _saved = call.Arg<JsonElement>().Clone());
    }

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private ValueTask<Result<WorkspaceDto>> Save(string culture, string values, string? before) =>
        new EditContentValuesHandler(_content, Bench.Workbench(_fields), _sender)
            .Handle(new EditContentValuesCommand(7, Note, Json(values), before is null ? null : Json(before), culture), Ct);

    private async Task NothingWasSaved()
    {
        await _content.DidNotReceiveWithAnyArgs().EditContentAsync(default!, default, default, default);
        await _content.DidNotReceiveWithAnyArgs().SetPostTranslationAsync(default, default, default!, default!, default);
    }

    /// <summary>What the studio's form sends: what was typed, and the values the field no longer has as it shows them.</summary>
    [Theory]
    [InlineData("en", """{"text":"New text","kicker":"Old kicker","byline":"Mona"}""", """{"text":"Body text","kicker":"Old kicker","byline":"Mona"}""")]
    [InlineData("ar", """{"text":"نص جديد","kicker":"العنوان القديم","byline":"Mona"}""", """{"text":"النص","kicker":"العنوان القديم","byline":"Mona"}""")]
    [InlineData("en", """{"text":"Body text","kicker":"Old kicker","byline":"Mona"}""", """{"text":"Body text","kicker":"Old kicker","byline":"Mona"}""")] // nothing typed: a style from the editor dialog
    public async Task A_value_taken_out_since_the_studio_showed_it_is_a_conflict(string culture, string values, string before)
    {
        var result = await Save(culture, values, before);

        result.Status.ShouldBe(ResultStatus.Conflict, string.Join("; ", result.Errors.Concat(result.ValidationErrors.Select(e => e.ErrorMessage))));
        await NothingWasSaved();
    }

    [Fact]
    public async Task Once_the_studio_shows_the_content_without_it_the_same_change_is_saved()
    {
        var result = await Save("en", """{"text":"New text","byline":"Mona"}""", """{"text":"Body text","byline":"Mona"}""");

        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors));
        var values = _saved.ShouldNotBeNull().GetProperty("content");
        JsonElement.DeepEquals(values, Json("""{"text":"New text","byline":"Mona"}""")).ShouldBeTrue(values.GetRawText());
    }

    [Fact]
    public async Task And_in_Arabic_as_the_translation()
    {
        var result = await Save("ar", """{"text":"نص جديد","byline":"Mona"}""", """{"text":"النص","byline":"Mona"}""");

        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors));
        _saved.ShouldBeNull();
        await _content.Received(1).SetPostTranslationAsync(7, 4, "ar",
            Arg.Is<IReadOnlyDictionary<string, IReadOnlyDictionary<string, OverlayText>>>(n => n[Node].Count == 1 && n[Node]["text"].Value.GetString() == "نص جديد"),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("en", "colour", """{"text":"New text","byline":"Mona","colour":"red"}""", """{"text":"Body text","byline":"Mona"}""")] // Content never held it
    [InlineData("ar", "colour", """{"text":"نص جديد","byline":"Mona","colour":"أحمر"}""", """{"text":"النص","byline":"Mona"}""")]
    [InlineData("en", "kicker", """{"text":"New text","kicker":"Old kicker","byline":"Mona"}""", """{"text":"Body text","byline":"Mona"}""")] // shown without it already
    [InlineData("ar", "kicker", """{"text":"نص جديد","kicker":"العنوان القديم","byline":"Mona"}""", """{"text":"النص","byline":"Mona"}""")]
    [InlineData("en", "kicker", """{"text":"New text","kicker":"Old kicker","byline":"Mona"}""", null)] // nothing said about what was shown
    public async Task A_value_that_neither_the_field_nor_Content_has_is_refused(string culture, string key, string values, string? before)
    {
        var result = await Save(culture, values, before);

        result.Status.ShouldBe(ResultStatus.Invalid);
        result.ValidationErrors.ShouldHaveSingleItem().ErrorMessage.ShouldContain($"'{key}'");
        await NothingWasSaved();
    }

    [Fact]
    public async Task A_value_Content_never_held_is_not_saved_by_saying_it_was_shown()
    {
        var result = await Save("en", """{"text":"New text","byline":"Mona","colour":"red"}""", """{"text":"Body text","byline":"Mona","colour":"red"}""");

        result.IsSuccess.ShouldBeFalse();
        await NothingWasSaved();
    }
}
