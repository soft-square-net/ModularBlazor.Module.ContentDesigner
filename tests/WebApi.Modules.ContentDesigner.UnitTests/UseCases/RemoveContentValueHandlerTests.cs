using Ardalis.Specification;
using Mediator;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.UseCases;

/// <summary>
/// A value Content holds for a content while the content's field version no longer defines it. DynamicFields reports it
/// (<c>unknown-value</c>), so Content refuses to send the content for review or to publish the post, and a values save
/// keeps it: the workspace names it, and it is taken out only by a request for that one value.
/// </summary>
public class RemoveContentValueHandlerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Note = "11111111-1111-1111-1111-111111111111";
    private const string Elsewhere = "99999999-9999-9999-9999-999999999999";
    private const string Node = "n-note";
    private const int Revision = 3;
    private const string Held = """{"text":"Body text","kicker":"Old kicker","byline":"Mona"}""";

    private readonly IContentApi _content = Substitute.For<IContentApi>();
    private readonly IFieldsApi _fields = Bench.Fields();
    private readonly ISender _sender = Substitute.For<ISender>();
    private readonly IReadRepository<PostDesign> _designs = Substitute.For<IReadRepository<PostDesign>>();
    private readonly WorkspaceDto _workspace = new(new WorkspacePost(7, "pub-7", "T", "post.news", 2, 4, null), [], null!, [],
        new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>(), null);

    /// <summary>The node Content was asked to save.</summary>
    private JsonElement? _saved;

    public RemoveContentValueHandlerTests()
    {
        _fields.GetFieldVersionAsync("block.note", 2, Arg.Any<CancellationToken>()).Returns(Task.FromResult<FieldVersionInfo?>(
            new FieldVersionInfo("block.note", 2, "WebPageElement", [new FieldValueInfo("text", "Text", "Text", false, false, null)], [])));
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

    /// <summary>What Content has: the note with these values, and the post's translations of them by language.</summary>
    private void Holds(string values, bool archived = false, int fieldVersion = 2, params (string Language, string Texts)[] translations)
    {
        var node = JsonSerializer.SerializeToElement(new
        {
            nodeId = Node, schemaId = "block.note", schemaVersion = fieldVersion, content = Json(values), style = new { size = "lg" }, children = Array.Empty<object>()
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
        await new RemoveContentValueHandler(_content, Bench.Workbench(_fields), _sender)
            .Handle(new RemoveContentValueCommand(7, Note, key, revision, Json(before), culture), Ct);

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
        result.Errors.ShouldBe(["The content changed in Content since the studio showed it; the post is reloaded. Look at the value again."]);
        _saved.ShouldBeNull();
    }

    // ───────────── the removal ─────────────

    [Fact]
    public async Task A_value_the_field_no_longer_has_is_taken_out_as_one_revision()
    {
        var result = await Remove("kicker");

        result.IsSuccess.ShouldBeTrue(Said(result));
        result.Value.ShouldBe(_workspace);
        await _content.Received(1).EditContentAsync(Note, 9, Arg.Any<JsonElement>(), Arg.Any<CancellationToken>());
        // Only that value: the field's own, the other one it dropped and the rest of the node are as Content had them.
        JsonElement.DeepEquals(_saved!.Value, Json("""
            {"nodeId":"n-note","schemaId":"block.note","schemaVersion":2,"content":{"text":"Body text","byline":"Mona"},"style":{"size":"lg"},"children":[]}
            """)).ShouldBeTrue(_saved.Value.GetRawText());
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"\"")]
    [InlineData("12.5")]
    [InlineData("false")]
    [InlineData("""["news","sport"]""")]
    [InlineData("""{"key":"eg","text":"Egypt"}""")]
    public async Task A_dropped_value_of_any_shape_is_taken_out(string held)
    {
        var values = """{"text":"Body text","kicker":HELD}""".Replace("HELD", held);
        Holds(values);

        var result = await Remove("kicker", values);

        result.IsSuccess.ShouldBeTrue(Said(result));
        JsonElement.DeepEquals(_saved!.Value.GetProperty("content"), Json("""{"text":"Body text"}""")).ShouldBeTrue(_saved.Value.GetRawText());
    }

    [Fact]
    public async Task The_workspace_is_answered_again_in_the_language_asked_for()
    {
        await Remove("kicker", culture: "ar");

        await _sender.Received(1).Send(new GetWorkspaceQuery(7, "ar"), Arg.Any<CancellationToken>());
    }

    // ───────────── what may not be taken out ─────────────

    [Theory]
    [InlineData("""{"text":"Body text","kicker":"Old kicker"}""")]
    [InlineData("""{"kicker":"Old kicker"}""")] // the field defines it, whether or not Content holds it
    public async Task A_value_the_field_still_has_is_not_taken_out(string values)
    {
        Holds(values);

        Refused(await Remove("text", values), "'text' is a value of 'block.note'. Only a value the field no longer has can be removed this way.");
    }

    [Fact]
    public async Task The_pins_of_the_contents_files_are_not_a_value_to_take_out()
    {
        const string values = """{"text":"Body text","$assets":{"a-1":{"alt":"A dog"}}}""";
        Holds(values);

        Refused(await Remove("$assets", values), "'$assets' is kept by the platform and cannot be removed.");
    }

    [Fact]
    public async Task A_key_Content_does_not_hold_is_refused() =>
        Refused(await Remove("colour"), "The content holds no value 'colour'.");

    [Fact]
    public async Task A_key_is_taken_as_it_is_written() =>
        Refused(await Remove("Kicker"), "The content holds no value 'Kicker'.");

    [Fact]
    public async Task A_request_that_names_no_value_is_refused()
    {
        Refused(await Remove(""), "Name the value to remove.");
        await _content.DidNotReceiveWithAnyArgs().GetPostAsync(default, default);
    }

    [Fact]
    public async Task What_the_studio_showed_has_to_come_with_the_request()
    {
        Refused(await Remove("kicker", "null"), "The values are a JSON object.");
        await _content.DidNotReceiveWithAnyArgs().GetPostAsync(default, default);
    }

    // ───────────── the checks of a values save ─────────────

    [Theory]
    [InlineData("""{"text":"Body text","kicker":"Another kicker","byline":"Mona"}""")] // the value itself changed since
    [InlineData("""{"text":"Older text","kicker":"Old kicker","byline":"Mona"}""")] // or another one
    [InlineData("""{"text":"Body text","byline":"Mona"}""")] // or it was not there when the studio read the post
    [InlineData("{}")]
    public async Task Values_changed_in_Content_since_the_studio_showed_them_are_a_conflict(string before) =>
        Conflicted(await Remove("kicker", before));

    [Fact]
    public async Task A_value_somebody_else_took_out_meanwhile_is_a_conflict()
    {
        Holds("""{"text":"Body text","byline":"Mona"}""");

        Conflicted(await Remove("kicker"));
    }

    [Fact]
    public async Task A_content_at_another_revision_than_the_studio_showed_is_a_conflict()
    {
        // In a translation the studio is shown the translated text, so only the revision tells that the original changed.
        Holds(Held, translations: ("ar", """{"kicker":"قديم"}"""));

        Conflicted(await Remove("kicker", """{"text":"Body text","kicker":"قديم","byline":"Mona"}""", "ar", revision: Revision - 1));
    }

    [Fact]
    public async Task In_a_translation_the_values_are_compared_as_the_studio_shows_them()
    {
        Holds(Held, translations: ("ar", """{"text":"النص","kicker":"قديم"}"""));

        var result = await Remove("kicker", """{"text":"النص","kicker":"قديم","byline":"Mona"}""", "ar");

        result.IsSuccess.ShouldBeTrue(Said(result));
        // The content keeps its original texts; only the value is gone.
        JsonElement.DeepEquals(_saved!.Value.GetProperty("content"), Json("""{"text":"Body text","byline":"Mona"}""")).ShouldBeTrue(_saved.Value.GetRawText());
    }

    [Fact]
    public async Task A_translation_that_changed_since_is_a_conflict()
    {
        Holds(Held, translations: ("ar", """{"kicker":"أحدث"}"""));

        Conflicted(await Remove("kicker", """{"text":"Body text","kicker":"قديم","byline":"Mona"}""", "ar"));
    }

    /// <summary>Content drops a value's translations itself, in every post that uses the content, in the save that takes the value out.</summary>
    [Fact]
    public async Task The_values_translations_are_left_to_Content()
    {
        Holds(Held, translations: [("ar", """{"kicker":"قديم"}"""), ("fr", """{"kicker":"Ancien"}""")]);

        var result = await Remove("kicker");

        result.IsSuccess.ShouldBeTrue(Said(result));
        await _content.DidNotReceiveWithAnyArgs().SetPostTranslationAsync(default, default, default!, default!, default);
    }

    [Fact]
    public async Task An_archived_content_is_refused()
    {
        Holds(Held, archived: true);

        Refused(await Remove("kicker"), "That content is archived.");
    }

    [Fact]
    public async Task A_content_of_another_post_is_refused()
    {
        var result = await new RemoveContentValueHandler(_content, Bench.Workbench(_fields), _sender)
            .Handle(new RemoveContentValueCommand(7, Elsewhere, "kicker", Revision, Json(Held)), Ct);

        Refused(result, "That content is not in this post.");
    }

    [Fact]
    public async Task A_post_the_caller_may_not_see_is_not_found()
    {
        _content.GetPostAsync(7, Arg.Any<CancellationToken>()).Returns((ContentPost?)null);

        (await Remove("kicker")).Status.ShouldBe(ResultStatus.NotFound);
        _saved.ShouldBeNull();
    }

    [Fact]
    public async Task A_content_the_caller_may_not_see_is_not_found()
    {
        _content.GetContentAsync(Note, Arg.Any<CancellationToken>()).Returns((LibraryContentDetail?)null);

        (await Remove("kicker")).Status.ShouldBe(ResultStatus.NotFound);
        _saved.ShouldBeNull();
    }

    [Fact]
    public async Task A_content_whose_field_version_is_not_known_is_left_alone()
    {
        // Nothing can be said to be dropped from a field nobody can read.
        _fields.GetFieldVersionAsync("block.note", 9, Arg.Any<CancellationToken>()).Returns(Task.FromResult<FieldVersionInfo?>(null));
        Holds(Held, fieldVersion: 9);

        Refused(await Remove("kicker"), "The field of this content is not known: edit it in Content.");
    }

    [Theory]
    [InlineData(403, ResultStatus.Forbidden)]
    [InlineData(409, ResultStatus.Conflict)]
    public async Task Content_decides_who_may_and_when(int answer, ResultStatus status)
    {
        _content.EditContentAsync(Note, 9, Arg.Any<JsonElement>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new ExternalApiException("Content", answer, "No."));

        (await Remove("kicker")).Status.ShouldBe(status);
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

    [Fact]
    public async Task The_workspace_names_the_values_a_contents_field_no_longer_has()
    {
        var content = await Shown();

        content.Dropped.ShouldNotBeNull().Select(d => (d.Key, d.Value.GetString())).ShouldBe([("kicker", "Old kicker"), ("byline", "Mona")]);
    }

    [Theory]
    [InlineData("""{"text":"Body text"}""")]
    [InlineData("""{}""")]
    [InlineData("""{"text":"Body text","$assets":{"a-1":{"alt":"A dog"}}}""")]
    public async Task A_content_that_holds_only_its_fields_values_has_none(string values)
    {
        Holds(values);

        (await Shown()).Dropped.ShouldBeNull();
    }

    [Fact]
    public async Task A_content_whose_field_version_is_not_known_has_none()
    {
        _fields.GetFieldVersionAsync("block.note", 9, Arg.Any<CancellationToken>()).Returns(Task.FromResult<FieldVersionInfo?>(null));
        Holds(Held, fieldVersion: 9);

        (await Shown()).Dropped.ShouldBeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("ar")]
    public async Task A_dropped_value_comes_as_Content_holds_it_with_the_posts_translations_of_it(string? culture)
    {
        Holds(Held, translations: [("ar", """{"text":"النص","kicker":"العنوان القديم"}"""), ("fr", """{"kicker":"Ancien surtitre","byline":"Mona"}""")]);

        var dropped = (await Shown(culture)).Dropped.ShouldNotBeNull();

        var kicker = dropped.Single(d => d.Key == "kicker");
        kicker.Value.GetString().ShouldBe("Old kicker");
        kicker.Translations.ShouldNotBeNull().Select(t => (t.Language, t.Value.GetString())).ShouldBe([("ar", "العنوان القديم"), ("fr", "Ancien surtitre")]);
        dropped.Single(d => d.Key == "byline").Translations.ShouldNotBeNull().Select(t => t.Language).ShouldBe(["fr"]);
    }

    [Fact]
    public async Task A_dropped_value_without_translations_lists_none()
    {
        Holds(Held, translations: ("ar", """{"text":"النص"}"""));

        (await Shown()).Dropped.ShouldNotBeNull().ShouldAllBe(d => d.Translations == null);
    }
}
