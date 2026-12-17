using Mediator;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary>
/// A values save of a content that Content holds a style for which the content's field version no longer defines.
/// DynamicFields' editor, as the dialog and inline in Properties, answers with the field's own styles only, and the save
/// takes its answer as the node's style: the dropped one must not go with it. The style is taken out only on request.
/// </summary>
public class DroppedStyleValuesSaveTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Note = "11111111-1111-1111-1111-111111111111";
    private const string Node = "n-note";
    private const string Values = """{"text":"Body text","breaking":false}""";
    private const string Style = """{"tone":"calm","bleed":"full"}""";

    private readonly IContentApi _content = Substitute.For<IContentApi>();
    private readonly IFieldsApi _fields = Bench.Fields();
    private readonly ISender _sender = Substitute.For<ISender>();

    /// <summary>The node Content was asked to save, and the Arabic texts it was asked to save for it.</summary>
    private JsonElement? _saved;
    private IReadOnlyDictionary<string, OverlayText>? _arabic;

    public DroppedStyleValuesSaveTests()
    {
        // The field has the styles "tone" and "width". It had "bleed" once, which Content still holds.
        Defines(["text", "breaking"], ["tone", "width"]);
        _sender.Send(Arg.Any<GetWorkspaceQuery>(), Arg.Any<CancellationToken>()).Returns(Result<WorkspaceDto>.Success(
            new WorkspaceDto(new WorkspacePost(7, "pub-7", "T", "post.news", 2, 4, null), [], null!, [],
                new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>(), null)));
        _content.When(c => c.EditContentAsync(Note, Arg.Any<int>(), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>()))
            .Do(call => _saved = call.Arg<JsonElement>().Clone());
        _content.When(c => c.SetPostTranslationAsync(7, Arg.Any<int>(), "ar",
                Arg.Any<IReadOnlyDictionary<string, IReadOnlyDictionary<string, OverlayText>>>(), Arg.Any<CancellationToken>()))
            .Do(call => _arabic = call.Arg<IReadOnlyDictionary<string, IReadOnlyDictionary<string, OverlayText>>>().GetValueOrDefault(Node));
        Holds(Values, Style);
    }

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private void Defines(string[] values, string[] styles) =>
        _fields.GetFieldVersionAsync("block.note", 2, Arg.Any<CancellationToken>()).Returns(Task.FromResult<FieldVersionInfo?>(
            new FieldVersionInfo("block.note", 2, "WebPageElement",
                [.. values.Select(key => new FieldValueInfo(key, key, key == "breaking" ? "Boolean" : "Text", false, false, null))],
                [.. styles.Select(key => new FieldStyleInfo(key, ["calm", "loud"], key == "width"))])));

    /// <summary>What Content has: the note with these values and this style, and their Arabic texts when given.</summary>
    private void Holds(string values, string style, Dictionary<string, string>? arabic = null)
    {
        var node = JsonSerializer.SerializeToElement(new
        {
            nodeId = Node, schemaId = "block.note", schemaVersion = 2, content = Json(values), style = Json(style), children = Array.Empty<object>()
        });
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
                    [Node] = arabic.ToDictionary(t => t.Key, t => new OverlayText(JsonSerializer.SerializeToElement(t.Value), "h"))
                })]
            };
        _content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns(post);
        _content.GetContentAsync(Note, Arg.Any<CancellationToken>()).Returns(new LibraryContentDetail(
            new LibraryContent(Note, Node, "block.note", 2, "draft", 3, null, null, null, DateTimeOffset.UnixEpoch), node, Version: 9));
    }

    /// <summary>A values save as the studio sends it: the values, and the style its editor answered (null for none).</summary>
    private async Task Save(string values, string? style, string? culture = null)
    {
        var result = await new EditContentValuesHandler(_content, Bench.Workbench(_fields), _sender)
            .Handle(new EditContentValuesCommand(7, Note, Json(values), null, culture, style is null ? null : Json(style)), Ct);
        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors.Concat(result.ValidationErrors.Select(e => e.ErrorMessage))));
    }

    private void SavedStyle(string expected)
    {
        var style = _saved.ShouldNotBeNull().GetProperty("style");
        JsonElement.DeepEquals(style, Json(expected)).ShouldBeTrue(style.GetRawText());
    }

    // ───────────── a style the field dropped ─────────────

    /// <summary>DynamicFields' editor answers with the styles the field has that are set, and nothing else.</summary>
    [Theory]
    [InlineData("\"full\"")]
    [InlineData("""{"base":"full","md":"half"}""")]
    [InlineData("\"\"")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("12.5")]
    public async Task A_style_the_field_dropped_is_not_deleted_by_a_save(string held)
    {
        Holds(Values, """{"tone":"calm","bleed":HELD}""".Replace("HELD", held));

        await Save("""{"text":"New text","breaking":false}""", """{"tone":"calm"}""");

        _saved.ShouldNotBeNull().GetProperty("content").GetProperty("text").GetString().ShouldBe("New text");
        SavedStyle("""{"tone":"calm","bleed":HELD}""".Replace("HELD", held));
    }

    [Fact]
    public async Task Every_style_the_field_dropped_stays_when_the_editor_answers_with_none()
    {
        Holds(Values, """{"bleed":"full","span":{"base":"full","md":"half"}}""");

        await Save("""{"text":"New text","breaking":false}""", "{}");

        SavedStyle("""{"bleed":"full","span":{"base":"full","md":"half"}}""");
    }

    [Theory]
    [InlineData("""{"tone":"loud","bleed":"full"}""")]
    [InlineData("""{"tone":"loud","bleed":"half"}""")]
    [InlineData("""{"tone":"loud","bleed":null}""")]
    public async Task A_style_the_field_dropped_stays_as_Content_has_it_whatever_is_sent_for_it(string sent)
    {
        await Save(Values, sent);

        SavedStyle("""{"tone":"loud","bleed":"full"}""");
    }

    [Fact]
    public async Task A_save_that_changes_nothing_but_leaves_the_dropped_style_out_changes_nothing_in_Content_either()
    {
        await Save(Values, """{"tone":"calm"}""");

        SavedStyle(Style);
        JsonElement.DeepEquals(_saved!.Value.GetProperty("content"), Json(Values)).ShouldBeTrue();
    }

    [Fact]
    public async Task A_save_without_a_style_keeps_the_nodes()
    {
        await Save("""{"text":"New text","breaking":false}""", null);

        SavedStyle(Style);
    }

    // ───────────── a style the field has ─────────────

    [Fact]
    public async Task A_style_the_field_has_is_changed_as_sent()
    {
        await Save(Values, """{"tone":"loud"}""");

        SavedStyle("""{"tone":"loud","bleed":"full"}""");
    }

    [Fact]
    public async Task A_style_the_field_has_is_set_as_sent()
    {
        await Save(Values, """{"tone":"calm","width":{"base":"calm","md":"loud"}}""");

        SavedStyle("""{"tone":"calm","width":{"base":"calm","md":"loud"},"bleed":"full"}""");
    }

    [Fact]
    public async Task A_style_the_field_has_is_cleared_by_leaving_it_out()
    {
        await Save(Values, "{}");

        SavedStyle("""{"bleed":"full"}""");
    }

    [Fact]
    public async Task A_field_that_has_no_styles_any_more_keeps_every_style_Content_holds()
    {
        Defines(["text", "breaking"], []);

        await Save("""{"text":"New text","breaking":false}""", "{}");

        SavedStyle(Style);
    }

    /// <summary>Without the field's list of styles nothing tells a cleared style from a dropped one, so no style is touched.</summary>
    [Theory]
    [InlineData("{}")]
    [InlineData("""{"tone":"loud"}""")]
    public async Task A_field_version_that_came_without_its_list_of_styles_leaves_Contents_style_as_it_is(string sent)
    {
        _fields.GetFieldVersionAsync("block.note", 2, Arg.Any<CancellationToken>()).Returns(Task.FromResult<FieldVersionInfo?>(
            new FieldVersionInfo("block.note", 2, "WebPageElement",
                [new FieldValueInfo("text", "text", "Text", false, false, null), new FieldValueInfo("breaking", "breaking", "Boolean", false, false, null)],
                [], ListsStyles: false)));

        await Save("""{"text":"New text","breaking":false}""", sent);

        _saved.ShouldNotBeNull().GetProperty("content").GetProperty("text").GetString().ShouldBe("New text");
        SavedStyle(Style);
    }

    // ───────────── a value and a style of the same name ─────────────

    [Fact]
    public async Task A_dropped_style_stays_beside_a_value_of_that_name_the_field_has()
    {
        Defines(["text", "bleed"], ["tone"]);
        Holds("""{"text":"Body text","bleed":"a value"}""", Style);

        await Save("""{"text":"Body text"}""", """{"tone":"calm"}""");

        // The value was cleared, as sent. The style of that name is not the value, and stays.
        JsonElement.DeepEquals(_saved.ShouldNotBeNull().GetProperty("content"), Json("""{"text":"Body text"}""")).ShouldBeTrue();
        SavedStyle(Style);
    }

    [Fact]
    public async Task A_style_the_field_has_is_cleared_beside_a_value_of_that_name_the_field_dropped()
    {
        Defines(["text"], ["tone", "bleed"]);
        Holds("""{"text":"Body text","bleed":"a value"}""", Style);

        await Save("""{"text":"Body text"}""", """{"tone":"calm"}""");

        // The style was cleared, as sent. The value of that name is not the style, and stays.
        JsonElement.DeepEquals(_saved.ShouldNotBeNull().GetProperty("content"), Json("""{"text":"Body text","bleed":"a value"}""")).ShouldBeTrue();
        SavedStyle("""{"tone":"calm"}""");
    }

    [Fact]
    public async Task A_value_and_a_style_of_one_name_are_both_kept_when_the_field_dropped_both()
    {
        Holds("""{"text":"Body text","bleed":"a value"}""", Style);

        await Save("""{"text":"New text"}""", """{"tone":"calm"}""");

        JsonElement.DeepEquals(_saved.ShouldNotBeNull().GetProperty("content"), Json("""{"text":"New text","bleed":"a value"}""")).ShouldBeTrue();
        SavedStyle(Style);
    }

    // ───────────── in a translated language ─────────────

    [Fact]
    public async Task A_save_in_a_translation_that_changes_the_content_keeps_a_style_the_field_dropped()
    {
        Holds(Values, Style, new() { ["text"] = "النص" });

        await Save("""{"text":"النص","breaking":true}""", """{"tone":"calm"}""", "ar");

        _saved.ShouldNotBeNull().GetProperty("content").GetProperty("breaking").GetBoolean().ShouldBeTrue();
        _saved.Value.GetProperty("content").GetProperty("text").GetString().ShouldBe("Body text");
        SavedStyle(Style);
        _arabic.ShouldBeNull();
    }

    [Fact]
    public async Task A_save_in_a_translation_that_changes_a_style_the_field_has_keeps_one_it_dropped()
    {
        Holds(Values, Style, new() { ["text"] = "النص" });

        await Save("""{"text":"النص","breaking":false}""", """{"tone":"loud"}""", "ar");

        SavedStyle("""{"tone":"loud","bleed":"full"}""");
    }

    [Fact]
    public async Task A_save_in_a_translation_that_only_translates_leaves_a_style_the_field_dropped_alone()
    {
        Holds(Values, Style, new() { ["text"] = "النص" });

        await Save("""{"text":"النص الجديد","breaking":false}""", """{"tone":"calm"}""", "ar");

        // Nothing of the post's own changed, the style included, so Content is not asked to save the content.
        _saved.ShouldBeNull();
        _arabic.ShouldNotBeNull()["text"].Value.GetString().ShouldBe("النص الجديد");
    }
}
