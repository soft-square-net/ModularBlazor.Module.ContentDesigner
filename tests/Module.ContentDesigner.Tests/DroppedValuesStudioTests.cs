using System.Globalization;
using System.Net;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using soft.square.net.Module.ContentDesigner.Panels;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Share.All;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;
using StudioProblem = soft.square.net.Module.ContentDesigner.Studio.StudioProblem;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// The module's API with one note: its field has only Text, and Content also holds a kicker (translated into Arabic)
/// and a byline for it. A values save keeps those, as the server does, the checks find each of them, and a removal takes
/// one out.
/// </summary>
internal sealed class NoteWithDroppedValues : HttpMessageHandler
{
    public const int Post = 7431; // not the post other tests' panels look up: the open sessions are shared
    public const string Note = "11111111-1111-1111-1111-111111111111";
    public const string Node = "n-1";

    public Dictionary<string, object> Values { get; } = new() { ["text"] = "Body", ["kicker"] = "Old kicker", ["byline"] = "Mona" };

    /// <summary>The post's Arabic texts of the note. They show in place of the original ones while <see cref="Culture"/> is Arabic.</summary>
    public Dictionary<string, object> Arabic { get; } = new() { ["text"] = "النص", ["kicker"] = "العنوان القديم" };

    public Dictionary<string, object> Style { get; } = [];

    /// <summary>The styles the note's field has. Any other style the note holds is one the field no longer has.</summary>
    public List<string> DefinedStyles { get; } = [];

    /// <summary>A second note in the post, on the same field, which holds its text and nothing else.</summary>
    public bool Twin { get; set; }
    public const string TwinNote = "22222222-2222-2222-2222-222222222222";

    public string Culture { get; set; } = "en";
    public int Revision { get; set; } = 3;
    public string Stage { get; set; } = "draft";
    public object? Lock { get; set; }

    /// <summary>The version of its field the note is on, and the values that version has.</summary>
    public int FieldVersion { get; set; } = 2;
    public List<string> Defined { get; } = ["text"];

    /// <summary>False: DynamicFields answered without the field, so the workspace names no value as dropped.</summary>
    public bool FieldKnown { get; set; } = true;

    /// <summary>Awaited by a check before it is answered, with the answer already made.</summary>
    public Func<Task> BeforeAnswer { get; set; } = () => Task.CompletedTask;

    public HttpStatusCode RemoveAnswer { get; set; } = HttpStatusCode.OK;
    public object[] RemoveProblems { get; set; } = [];
    public List<JsonElement> Removals { get; } = [];
    public List<JsonElement> Saves { get; } = [];
    public List<JsonElement> Checks { get; } = [];
    public List<string> Calls { get; } = [];

    public static string NoValue(string key) => $"'block.note' has no value '{key}'.";

    public async Task<StudioSession> OpenAsync()
    {
        var client = new ContentDesignerClient(new HttpClient(this) { BaseAddress = new Uri("http://localhost/") });
        var session = new StudioSession(Post, () => client, e => e.Message, (_, _) => ValueTask.CompletedTask, new NoDrafts(), "editor-1")
        {
            CheckDelay = TimeSpan.Zero
        };
        (await session.OpenAsync()).ShouldBeTrue(session.Error);
        Calls.Clear();
        return session;
    }

    private sealed class NoDrafts : IDraftStore
    {
        public Task<bool> SaveAsync(string key, StoredDraft draft) => Task.FromResult(true);
        public Task<StoredDraft?> LoadAsync(string key) => Task.FromResult<StoredDraft?>(null);
        public Task RemoveAsync(string key) => Task.CompletedTask;
    }

    private IEnumerable<string> Dropped => Values.Keys.Where(k => !Defined.Contains(k));

    /// <summary>The note's values as the post is read now.</summary>
    private Dictionary<string, object> Shown =>
        Culture == "ar" ? Values.ToDictionary(v => v.Key, v => Arabic.GetValueOrDefault(v.Key, v.Value)) : Values;

    private object Workspace()
    {
        object[] dropped = [.. Dropped.Where(_ => FieldKnown).Select(key => new
        {
            key, value = Values[key],
            translations = Arabic.TryGetValue(key, out var text) ? new[] { new { language = "ar", value = text } } : null
        })];
        object[] droppedStyles = [.. Style.Where(s => FieldKnown && !DefinedStyles.Contains(s.Key)).Select(s => new { key = s.Key, value = s.Value })];
        var blockFields = new Dictionary<string, object[]>();
        if (FieldKnown) blockFields["block.note"] = [.. Defined.Select(key => new { key, label = key == "text" ? "Text" : key, kind = "Text" })];
        object Held(string id, string node, object[]? without, object[]? withoutStyles) => new
        {
            contentId = id, nodeId = node, fieldKey = "block.note", fieldVersion = FieldVersion, stage = Stage, revision = Revision,
            @lock = Lock, dropped = without, droppedStyles = withoutStyles
        };
        object Block(string id, string node, object content) =>
            new { id, nodeId = node, fieldKey = "block.note", fieldVersion = FieldVersion, content, style = Style };
        var note = Held(Note, Node, dropped.Length == 0 ? null : dropped, droppedStyles.Length == 0 ? null : droppedStyles);
        var block = Block(Note, Node, Shown);
        return new
        {
            post = new { id = Post, publicId = "pub", title = "A post", kind = "post.news", kindVersion = 1, version = 1 },
            contents = Twin ? [note, Held(TwinNote, "n-2", null, null)] : new[] { note },
            document = new
            {
                kind = "post.news", title = "A post", culture = Culture, direction = Culture == "ar" ? "rtl" : "ltr", root = new { headline = "A post" },
                contents = Twin ? [block, Block(TwinNote, "n-2", new { text = "Body" })] : new[] { block }
            },
            kindValues = Array.Empty<object>(),
            blockFields,
            fieldStyles = new { },
            design = new
            {
                postId = Post, publicId = "pub", kind = "post.news", version = 1,
                draft = StudioJson.ToApi(new DViews(new DView([new DRegion("body", "Section")], [new DPlacement("content:" + Note, "body", 0)]),
                    DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile)))
            },
            rights = new { postId = Post, canArrange = true, canPublish = true }
        };
    }

    private static object Finding(string path, string key) =>
        new { severity = "Error", code = "content", issueCode = "unknown-value", path, message = NoValue(key), nodeId = Node };

    /// <summary>A style that came with a values save, as the server stores it: with the styles the field dropped as they are held.</summary>
    private void StoreStyle(JsonElement sent)
    {
        var held = Style.Where(s => !DefinedStyles.Contains(s.Key)).ToList();
        Style.Clear();
        foreach (var came in sent.EnumerateObject()) Style[came.Name] = came.Value.Clone();
        foreach (var kept in held) Style[kept.Key] = kept.Value;
    }

    /// <summary>
    /// A values save the server does not take: a conflict when the values sent as shown are not what the post shows now,
    /// and after that a value that neither the field nor Content has.
    /// </summary>
    private HttpResponseMessage? Refused(JsonElement sent)
    {
        if (sent.TryGetProperty("before", out var before) && before.ValueKind == JsonValueKind.Object
            && !JsonElement.DeepEquals(before, JsonSerializer.SerializeToElement(Shown)))
            return Json(new { status = 409, detail = "The content changed in Content." }, HttpStatusCode.Conflict);
        var unknown = sent.GetProperty("values").EnumerateObject().Select(p => p.Name).FirstOrDefault(k => !Defined.Contains(k) && !Values.ContainsKey(k));
        return unknown is null ? null : Json(new { status = 400, detail = $"'{unknown}' is not a value of 'block.note'." }, HttpStatusCode.BadRequest);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var path = request.RequestUri!.AbsolutePath;
        async Task<JsonElement> Body() => JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement.Clone();
        if (path.EndsWith($"/contents/{Note}/values/remove", StringComparison.Ordinal))
        {
            Calls.Add("remove");
            var sent = await Body();
            Removals.Add(sent);
            if (RemoveAnswer != HttpStatusCode.OK) return Json(new { status = (int)RemoveAnswer, detail = "No.", problems = RemoveProblems }, RemoveAnswer);
            Values.Remove(sent.GetProperty("key").GetString()!);
            Revision++;
            return Json(Workspace());
        }
        if (path.EndsWith("/values", StringComparison.Ordinal))
        {
            Calls.Add("save");
            var sent = await Body();
            Saves.Add(sent);
            if (Refused(sent) is { } refused) return refused;
            // As the server stores it: the field's value (in Arabic, as its translation), and what the field dropped as it was held.
            if (sent.GetProperty("values").TryGetProperty("text", out var text)) (Culture == "ar" ? Arabic : Values)["text"] = text.GetString()!;
            if (sent.TryGetProperty("style", out var style) && style.ValueKind == JsonValueKind.Object) StoreStyle(style);
            Revision++;
            return Json(Workspace());
        }
        if (path.EndsWith("/check-node", StringComparison.Ordinal))
        {
            Calls.Add("check");
            var sent = await Body();
            Checks.Add(sent);
            var held = sent.GetProperty("content").EnumerateObject().Select(p => p.Name).Where(k => k != "text");
            var answer = Json(new { problems = held.Select(k => Finding("/content/" + k, k)).ToArray() });
            await BeforeAnswer();
            return answer;
        }
        if (path.EndsWith("/design/check", StringComparison.Ordinal))
        {
            var answer = Json(new
            {
                valid = false, errors = 3, warnings = 0, ampCssLimit = 75000,
                problems = Dropped.Select(k => Finding("/children/0/content/" + k, k))
                    .Append(new { severity = "Error", code = "content", issueCode = "unknown-value", path = "/children/0/content/text", message = "About a value the field has.", nodeId = Node })
                    .ToArray()
            });
            await BeforeAnswer();
            return answer;
        }
        if (path.EndsWith("/lock", StringComparison.Ordinal))
            return Json(new { applies = true, @lock = new { holderId = "me", expiresAt = DateTimeOffset.UtcNow.AddMinutes(30), mine = true } });
        if (path.EndsWith("/workspace", StringComparison.Ordinal))
        {
            Calls.Add("workspace");
            return Json(Workspace());
        }
        if (path.EndsWith("/rights", StringComparison.Ordinal)) return Json(new { postId = Post, canArrange = true, canPublish = true });
        if (path.EndsWith("/events", StringComparison.Ordinal)) return Json(new { events = Array.Empty<object>(), last = 0, more = false });
        return Json(Array.Empty<object>());
    }

    private static HttpResponseMessage Json(object value, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(JsonSerializer.Serialize(value, StudioJson.Options), System.Text.Encoding.UTF8, "application/json") };
}

/// <summary>
/// A value Content holds for a content while the content's field no longer has it: Content refuses review and publishing
/// while it is there, and a values save keeps it. The studio takes it out with a request of its own.
/// </summary>
public sealed class DroppedValueSessionTests
{
    private const string Note = NoteWithDroppedValues.Note;
    private const string Node = NoteWithDroppedValues.Node;

    private readonly NoteWithDroppedValues _api = new();

    private static string[] Keys(StudioSession session) => [.. session.DroppedValuesOf(Note).Select(d => d.Key)];

    private static string[] Messages(StudioSession session) => [.. session.Problems.Select(p => p.Message).Order(StringComparer.Ordinal)];

    /// <summary>The values the Problems rows offer to remove, a row without one as null.</summary>
    private static string?[] Offered(StudioSession session) => [.. session.Problems.Select(p => session.DroppedValueOf(p)?.Key).Order(StringComparer.Ordinal)];

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static void Same(JsonElement actual, string expected) =>
        JsonElement.DeepEquals(actual, JsonDocument.Parse(expected).RootElement).ShouldBeTrue(actual.GetRawText());

    [Fact]
    public async Task The_studio_names_the_values_a_contents_field_no_longer_has()
    {
        var session = await _api.OpenAsync();

        Keys(session).ShouldBe(["kicker", "byline"]);
        session.RemovalBlockedReason(Note).ShouldBeNull();
    }

    [Fact]
    public async Task A_value_is_removed_by_a_request_of_its_own()
    {
        var session = await _api.OpenAsync();
        var saved = 0;
        session.PageSaved += () => saved++;

        (await session.RemoveDroppedValueAsync(Note, "kicker", 3)).ShouldBeTrue(session.Error);

        var sent = _api.Removals.ShouldHaveSingleItem();
        sent.GetProperty("key").GetString().ShouldBe("kicker");
        sent.GetProperty("revision").GetInt32().ShouldBe(3);
        sent.GetProperty("culture").GetString().ShouldBe("en");
        JsonElement.DeepEquals(sent.GetProperty("before"), Json(new { text = "Body", kicker = "Old kicker", byline = "Mona" })).ShouldBeTrue(sent.GetRawText());
        _api.Calls.ShouldNotContain("save");
        Keys(session).ShouldBe(["byline"]);
        saved.ShouldBe(1);
    }

    [Fact]
    public async Task The_values_finding_of_the_last_Check_goes_and_the_other_ones_stay()
    {
        var session = await _api.OpenAsync();
        await session.CheckAsync();
        Messages(session).ShouldContain(NoteWithDroppedValues.NoValue("kicker"));

        (await session.RemoveDroppedValueAsync(Note, "kicker", 3)).ShouldBeTrue(session.Error);

        Messages(session).ShouldBe([NoteWithDroppedValues.NoValue("byline")]);
    }

    [Fact]
    public async Task What_Content_refused_about_the_value_goes_with_it()
    {
        var session = await _api.OpenAsync();
        session.Refusals.Add(null,
        [
            new ContentRefusal(null, Node, "publish", "/children/0/content/kicker", "The post holds a kicker.", "unknown-value"),
            new ContentRefusal(null, Node, "publish", "/children/0/content/byline", "The post holds a byline.", "unknown-value")
        ]);

        (await session.RemoveDroppedValueAsync(Note, "kicker", 3)).ShouldBeTrue(session.Error);

        session.Refusals.All.Select(r => r.Message).ShouldBe(["The post holds a byline."]);
    }

    [Fact]
    public async Task A_content_changed_meanwhile_is_read_again_and_nothing_is_removed()
    {
        var session = await _api.OpenAsync();
        _api.RemoveAnswer = HttpStatusCode.Conflict;

        (await session.RemoveDroppedValueAsync(Note, "kicker", 3)).ShouldBeFalse();

        session.Error.ShouldBe("Someone changed this content in Content meanwhile; it is reloaded. Look at the value again.");
        _api.Calls.ShouldContain("workspace");
        Keys(session).ShouldBe(["kicker", "byline"]);
    }

    [Fact]
    public async Task What_Content_refused_the_removal_for_shows_in_Problems()
    {
        var session = await _api.OpenAsync();
        _api.RemoveAnswer = HttpStatusCode.UnprocessableEntity;
        _api.RemoveProblems = [new { path = "/content/text", message = "Text is required.", nodeId = Node }];

        (await session.RemoveDroppedValueAsync(Note, "kicker", 3)).ShouldBeFalse();

        session.Error.ShouldBe("Content refused to remove the value: see Problems.");
        session.Refusals.Of(Note).Select(r => r.Message).ShouldBe(["Text is required."]);
    }

    [Fact]
    public async Task A_content_Content_does_not_let_the_caller_change_is_read_only_from_then_on()
    {
        var session = await _api.OpenAsync();
        _api.RemoveAnswer = HttpStatusCode.Forbidden;

        (await session.RemoveDroppedValueAsync(Note, "kicker", 3)).ShouldBeFalse();

        session.CanEditValues(Note).ShouldBeFalse();
        session.RemovalBlockedReason(Note).ShouldBe("Content does not let you change this content.");
        (await session.RemoveDroppedValueAsync(Note, "kicker", 3)).ShouldBeFalse();
        _api.Removals.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Nothing_is_asked_for_while_someone_else_holds_the_content()
    {
        _api.Lock = new { holderId = "w2", holderName = "Sara", expiresAt = DateTimeOffset.UtcNow.AddMinutes(30), mine = false };
        var session = await _api.OpenAsync();

        session.RemovalBlockedReason(Note).ShouldNotBeNull().ShouldContain("Sara");
        (await session.RemoveDroppedValueAsync(Note, "kicker", 3)).ShouldBeFalse();

        _api.Removals.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("colour")] // Content does not hold it
    [InlineData("text")] // the field has it
    public async Task Nothing_is_asked_for_a_value_that_is_not_one_of_them(string key)
    {
        var session = await _api.OpenAsync();

        (await session.RemoveDroppedValueAsync(Note, key, 3)).ShouldBeFalse();

        session.Error.ShouldBe("This value is not there any more.");
        _api.Removals.ShouldBeEmpty();
    }

    [Fact]
    public async Task Values_typed_and_not_applied_come_first()
    {
        var session = await _api.OpenAsync();
        await session.CheckValuesAsync(Note, Json(new { text = "Body, still typing", kicker = "Old kicker", byline = "Mona" }));

        session.RemovalBlockedReason(Note).ShouldBe("Apply or cancel your changes to this content's values first.");
        (await session.RemoveDroppedValueAsync(Note, "kicker", 3)).ShouldBeFalse();
        _api.Removals.ShouldBeEmpty();

        session.DropDraftCheck(Note);
        session.RemovalBlockedReason(Note).ShouldBeNull();
    }

    [Fact]
    public async Task Typing_back_to_the_saved_values_is_not_typing()
    {
        var session = await _api.OpenAsync();
        await session.CheckValuesAsync(Note, Json(new { text = "Body, still typing", kicker = "Old kicker", byline = "Mona" }));

        await session.CheckValuesAsync(Note, Json(new { text = "Body", kicker = "Old kicker", byline = "Mona" }));

        session.RemovalBlockedReason(Note).ShouldBeNull();
    }

    /// <summary>DynamicFields' editor builds its values from the field's, so what it sends leaves these values out.</summary>
    [Fact]
    public async Task An_editors_values_that_only_leave_those_out_are_not_typing()
    {
        var session = await _api.OpenAsync();

        await session.CheckValuesAsync(Note, Json(new { text = "Body" }));

        session.RemovalBlockedReason(Note).ShouldBeNull();
    }

    [Fact]
    public async Task The_check_before_a_save_is_not_typing()
    {
        var session = await _api.OpenAsync();

        await session.CheckValuesAsync(Note, Json(new { text = "Applied" }), now: true);

        session.RemovalBlockedReason(Note).ShouldBeNull();
    }

    [Theory]
    [InlineData("unknown-value", Node, "/children/0/content/kicker", "kicker")] // the Check, and a refused publish
    [InlineData("unknown-value", Node, "/content/byline", "byline")] // the check of the content alone
    [InlineData(null, Node, "/content/kicker", "kicker")] // Content's feed names no code
    [InlineData("unknown-value", Node, "/content/text", null)] // a value the field has
    [InlineData("unknown-value", Node, "/content/colour", null)] // not one Content holds
    [InlineData("unknown-value", "n-other", "/children/0/content/kicker", null)] // another node
    [InlineData("unknown-value", null, "/children/0/content/kicker", null)] // no node known
    [InlineData("required", Node, "/content/kicker", null)] // another problem
    [InlineData("unknown-value", Node, "/content/kicker/0", null)] // inside a value
    [InlineData("unknown-value", Node, "/children/0", null)] // the node itself
    public async Task A_problem_about_such_a_value_offers_its_removal(string? code, string? node, string path, string? offered)
    {
        var session = await _api.OpenAsync();
        var finding = new StudioProblem(new DesignProblem { Code = "content", IssueCode = code, Path = path, Message = "m", NodeId = node }, null, node, "m");
        var refusal = new StudioProblem(null, new ContentRefusal(null, node, "publish", path, "m", code), node, "m");

        session.DroppedValueOf(finding)?.Key.ShouldBe(offered);
        (session.DroppedValueOf(finding) is null).ShouldBe(offered is null);
        session.DroppedValueOf(refusal)?.Key.ShouldBe(offered);
        (session.DroppedValueOf(refusal) is null).ShouldBe(offered is null);
    }

    [Theory]
    [InlineData("a/b", "/content/a~1b")]
    [InlineData("a~b", "/content/a~0b")]
    [InlineData("a~1b", "/content/a~01b")]
    public async Task A_key_is_found_by_its_escaped_path(string key, string path)
    {
        _api.Values[key] = "odd";
        var session = await _api.OpenAsync();

        session.DroppedValueOf(new StudioProblem(null, new ContentRefusal(null, Node, "publish", path, "m"), Node, "m"))
            .ShouldBe((Note, key));
    }

    // ───────────── a values save, and the check that comes with it ─────────────

    /// <summary>
    /// The dialog answers with the field's own values. That is what the values save carries, the server keeps the rest
    /// (the server's tests), and Problems goes on naming what was kept, with its removal.
    /// </summary>
    [Fact]
    public async Task After_a_save_from_the_editor_dialog_the_values_and_their_problems_are_still_there()
    {
        var session = await _api.OpenAsync();
        (await session.CheckAsync()).ShouldBeTrue(session.Error);
        Messages(session).ShouldContain(NoteWithDroppedValues.NoValue("kicker"));
        var dialogs = new EditorDialogs { Answer = _ => DialogResult.Ok(new { content = new { text = "From the dialog" }, style = new { } }) }
            .WithDynamicFields();

        (await session.OpenValueEditorAsync(dialogs, Note)).ShouldBeTrue(session.Error);

        Same(_api.Saves.ShouldHaveSingleItem().GetProperty("values"), """{"text":"From the dialog"}""");
        Same(_api.Checks.ShouldHaveSingleItem().GetProperty("content"), """{"text":"From the dialog","kicker":"Old kicker","byline":"Mona"}""");
        Keys(session).ShouldBe(["kicker", "byline"]);
        Messages(session).ShouldBe([NoteWithDroppedValues.NoValue("byline"), NoteWithDroppedValues.NoValue("kicker")]);
        Offered(session).ShouldBe(["byline", "kicker"]);
    }

    /// <summary>The editor's answer lacks them, and a save keeps them: what is checked is what will be saved.</summary>
    [Fact]
    public async Task An_editors_values_are_checked_with_the_values_that_stay()
    {
        var session = await _api.OpenAsync();

        await session.CheckValuesAsync(Note, Json(new { text = "Body, still typing" }));

        Same(_api.Checks.ShouldHaveSingleItem().GetProperty("content"), """{"text":"Body, still typing","kicker":"Old kicker","byline":"Mona"}""");
        Offered(session).ShouldBe(["byline", "kicker"]);
    }

    /// <summary>
    /// In a translated language the post shows a dropped value's translation, and the studio's form sends that back.
    /// Content keeps the value itself, whatever comes for it, so that is what is checked.
    /// </summary>
    [Theory]
    [InlineData("""{"text":"نص جديد"}""")] // DynamicFields' editor leaves them out
    [InlineData("""{"text":"نص جديد","kicker":"العنوان القديم","byline":"Mona"}""")] // the studio's form sends them back as shown
    public async Task A_save_in_Arabic_is_checked_with_the_values_as_Content_holds_them(string values)
    {
        _api.Culture = "ar";
        var session = await _api.OpenAsync();
        session.Culture.ShouldBe("ar");
        (await session.CheckAsync()).ShouldBeTrue(session.Error);

        (await session.EditContentValuesAsync(Note, JsonDocument.Parse(values).RootElement.Clone(),
            Json(new { text = "النص", kicker = "العنوان القديم", byline = "Mona" }))).ShouldBeTrue(session.Error);

        var sent = _api.Saves.ShouldHaveSingleItem();
        sent.GetProperty("culture").GetString().ShouldBe("ar");
        Same(sent.GetProperty("values"), values); // nothing is added to what is saved
        Same(_api.Checks.ShouldHaveSingleItem().GetProperty("content"), """{"text":"نص جديد","kicker":"Old kicker","byline":"Mona"}""");
        Offered(session).ShouldBe(["byline", "kicker"]);
    }

    /// <summary>Without them, the values left are the very ones the editor sent, so those alone do not say the check is old.</summary>
    [Fact]
    public async Task The_problems_of_values_somebody_else_removed_go_with_them()
    {
        var session = await _api.OpenAsync();
        await session.CheckValuesAsync(Note, Json(new { text = "Body" }));
        Offered(session).ShouldBe(["byline", "kicker"]);

        _api.Values.Remove("kicker");
        _api.Values.Remove("byline");
        (await session.ReloadPostAsync()).ShouldBeTrue(session.Error);

        Keys(session).ShouldBeEmpty();
        Messages(session).ShouldBeEmpty();
    }

    [Fact]
    public async Task After_a_save_the_problem_of_a_value_still_goes_with_the_value()
    {
        var session = await _api.OpenAsync();
        (await session.CheckAsync()).ShouldBeTrue(session.Error);
        (await session.EditContentValuesAsync(Note, Json(new { text = "Body" }), Json(new { text = "Body", kicker = "Old kicker", byline = "Mona" }))).ShouldBeTrue(session.Error);
        Offered(session).ShouldBe(["byline", "kicker"]);

        (await session.RemoveDroppedValueAsync(Note, "kicker", _api.Revision)).ShouldBeTrue(session.Error);

        Messages(session).ShouldBe([NoteWithDroppedValues.NoValue("byline")]);
        Offered(session).ShouldBe(["byline"]);
    }

    // ───────────── a value somebody else removes ─────────────

    /// <summary>Somebody else takes the kicker out of the note and the studio reads the post again. The byline is still held.</summary>
    private async Task SomebodyRemovesTheKickerAsync(StudioSession session)
    {
        _api.Values.Remove("kicker");
        (await session.ReloadPostAsync()).ShouldBeTrue(session.Error);
        Keys(session).ShouldBe(["byline"]);
    }

    /// <summary>The removal changes the note's values, which alone does not make the check an old one.</summary>
    [Theory]
    [InlineData("en", """{"text":"Body"}""")] // DynamicFields' editor leaves such values out
    [InlineData("en", """{"text":"Body","kicker":"Old kicker","byline":"Mona"}""")] // the studio's form sends them back as shown
    [InlineData("ar", """{"text":"النص"}""")]
    [InlineData("ar", """{"text":"النص","kicker":"العنوان القديم","byline":"Mona"}""")] // shown as its translation
    public async Task Only_the_problem_of_the_value_somebody_else_removed_goes(string culture, string values)
    {
        _api.Culture = culture;
        var session = await _api.OpenAsync();
        session.Culture.ShouldBe(culture);
        await session.CheckValuesAsync(Note, JsonDocument.Parse(values).RootElement.Clone(), now: true);
        Offered(session).ShouldBe(["byline", "kicker"]);

        await SomebodyRemovesTheKickerAsync(session);

        Messages(session).ShouldBe([NoteWithDroppedValues.NoValue("byline")]);
        Offered(session).ShouldBe(["byline"]);
    }

    [Fact]
    public async Task So_does_a_problem_the_last_Check_found()
    {
        var session = await _api.OpenAsync();
        (await session.CheckAsync()).ShouldBeTrue(session.Error);
        Messages(session).ShouldBe([NoteWithDroppedValues.NoValue("byline"), NoteWithDroppedValues.NoValue("kicker"), "About a value the field has."]);

        await SomebodyRemovesTheKickerAsync(session);

        Messages(session).ShouldBe([NoteWithDroppedValues.NoValue("byline"), "About a value the field has."]);
    }

    /// <summary>The check of the note stands in place of the last Check's findings of it, after the removal as before.</summary>
    [Fact]
    public async Task The_last_Check_does_not_bring_the_problem_back()
    {
        var session = await _api.OpenAsync();
        (await session.CheckAsync()).ShouldBeTrue(session.Error);
        await session.CheckValuesAsync(Note, Json(new { text = "Body" }), now: true);
        Messages(session).ShouldBe([NoteWithDroppedValues.NoValue("byline"), NoteWithDroppedValues.NoValue("kicker")]);

        await SomebodyRemovesTheKickerAsync(session);

        Messages(session).ShouldBe([NoteWithDroppedValues.NoValue("byline")]);
    }

    /// <summary>A check of values that changed since stops holding, and the last Check's findings of the note show again.</summary>
    [Fact]
    public async Task Nor_when_somebody_changed_the_values_too()
    {
        var session = await _api.OpenAsync();
        (await session.CheckAsync()).ShouldBeTrue(session.Error);
        await session.CheckValuesAsync(Note, Json(new { text = "Body" }), now: true);
        Messages(session).ShouldBe([NoteWithDroppedValues.NoValue("byline"), NoteWithDroppedValues.NoValue("kicker")]);

        _api.Values["text"] = "Somebody else's";
        await SomebodyRemovesTheKickerAsync(session);

        Messages(session).ShouldBe([NoteWithDroppedValues.NoValue("byline"), "About a value the field has."]);
    }

    /// <summary>The check was asked for while Content still held the value, and is answered after the post was read without it.</summary>
    [Theory]
    [InlineData(false)] // a check of the note
    [InlineData(true)] // a whole Check
    public async Task Nor_does_an_answer_that_was_on_its_way(bool whole)
    {
        var session = await _api.OpenAsync();
        var asked = new TaskCompletionSource();
        var answer = new TaskCompletionSource();
        _api.BeforeAnswer = () =>
        {
            asked.SetResult();
            return answer.Task;
        };
        Task check = whole ? session.CheckAsync() : session.CheckValuesAsync(Note, Json(new { text = "Body" }), now: true);
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(10), Xunit.TestContext.Current.CancellationToken);

        await SomebodyRemovesTheKickerAsync(session);
        answer.SetResult();
        await check;

        Messages(session).ShouldNotContain(NoteWithDroppedValues.NoValue("kicker"));
        Messages(session).ShouldContain(NoteWithDroppedValues.NoValue("byline"));
    }

    [Fact]
    public async Task The_problem_that_stays_is_still_about_the_saved_values()
    {
        var session = await _api.OpenAsync();
        (await session.EditContentValuesAsync(Note, Json(new { text = "New body" }), Json(new { text = "Body", kicker = "Old kicker", byline = "Mona" }))).ShouldBeTrue(session.Error);
        session.Problems.Select(p => session.IsUnsaved(p)).ShouldBe([false, false]);

        await SomebodyRemovesTheKickerAsync(session);

        var problem = session.Problems.ShouldHaveSingleItem();
        problem.Message.ShouldBe(NoteWithDroppedValues.NoValue("byline"));
        session.IsUnsaved(problem).ShouldBeFalse();
    }

    [Fact]
    public async Task The_problem_that_stays_is_still_about_values_not_saved_yet()
    {
        var session = await _api.OpenAsync();
        await session.CheckValuesAsync(Note, Json(new { text = "Body, still typing" }));
        session.Problems.Select(p => session.IsUnsaved(p)).ShouldBe([true, true]);

        await SomebodyRemovesTheKickerAsync(session);

        var problem = session.Problems.ShouldHaveSingleItem();
        problem.Message.ShouldBe(NoteWithDroppedValues.NoValue("byline"));
        session.IsUnsaved(problem).ShouldBeTrue();
    }

    [Fact]
    public async Task The_problem_of_a_value_only_an_editor_sent_stays()
    {
        var session = await _api.OpenAsync();
        await session.CheckValuesAsync(Note, Json(new { text = "Body", colour = "red" }));
        Messages(session).ShouldBe([NoteWithDroppedValues.NoValue("byline"), NoteWithDroppedValues.NoValue("colour"), NoteWithDroppedValues.NoValue("kicker")]);

        await SomebodyRemovesTheKickerAsync(session);

        Messages(session).ShouldBe([NoteWithDroppedValues.NoValue("byline"), NoteWithDroppedValues.NoValue("colour")]);
    }

    /// <summary>The studio's form keeps what it loaded when somebody changed more than that value, so its Apply would send the value again.</summary>
    [Fact]
    public async Task Values_that_still_carry_it_are_checked_again()
    {
        var session = await _api.OpenAsync();
        var typed = Json(new { text = "Body, still typing", kicker = "Old kicker", byline = "Mona" });
        await session.CheckValuesAsync(Note, typed);

        await SomebodyRemovesTheKickerAsync(session);
        Messages(session).ShouldBe([NoteWithDroppedValues.NoValue("byline")]);
        await session.CheckValuesAsync(Note, typed, now: true);

        _api.Checks.Count.ShouldBe(2);
        Messages(session).ShouldBe([NoteWithDroppedValues.NoValue("byline"), NoteWithDroppedValues.NoValue("kicker")]);
    }

    /// <summary>Without the field the workspace names none of them, which is not a removal.</summary>
    [Fact]
    public async Task The_problems_stay_while_Content_holds_the_values_even_when_they_are_not_named()
    {
        var session = await _api.OpenAsync();
        await session.CheckValuesAsync(Note, Json(new { text = "Body" }), now: true);

        _api.FieldKnown = false;
        (await session.ReloadPostAsync()).ShouldBeTrue(session.Error);

        Keys(session).ShouldBeEmpty();
        Messages(session).ShouldBe([NoteWithDroppedValues.NoValue("byline"), NoteWithDroppedValues.NoValue("kicker")]);
    }

    /// <summary>The check was made against the version that did not have the value.</summary>
    [Fact]
    public async Task A_check_goes_when_the_content_moves_to_a_field_version_that_has_the_value_again()
    {
        var session = await _api.OpenAsync();
        await session.CheckValuesAsync(Note, Json(new { text = "Body" }), now: true);

        _api.FieldVersion = 3;
        _api.Defined.Add("byline");
        (await session.ReloadPostAsync()).ShouldBeTrue(session.Error);

        Keys(session).ShouldBe(["kicker"]);
        Messages(session).ShouldBeEmpty();
    }
}

/// <summary>A values save through DynamicFields' editor inline in Properties: the other of the two editors.</summary>
public sealed class DroppedValueInlineEditorTests : BunitContext
{
    private const string Note = NoteWithDroppedValues.Note;

    private sealed class Panels : IStudioPanels
    {
        private static readonly ShellContribution NodeEditor =
            new("Module.DynamicFields:" + NodeEditorKeys.PanelId, "studio-panel", "Values", "DynamicFields.NodeEditor");

        public IReadOnlyList<ShellContribution> For(string studio, IEnumerable<string>? contextKeys = null) =>
            studio == NodeEditorKeys.Studio ? [NodeEditor] : [];

        public ShellContribution? Find(string id) => id == NodeEditor.Id ? NodeEditor : null;

#pragma warning disable CS0067 // the catalog never changes in a test
        public event Action? Changed;
#pragma warning restore CS0067
    }

    private sealed class Context : IPageContext
    {
        private readonly Dictionary<string, string> _values = [];
        public IReadOnlyDictionary<string, string> Values => _values;
        public string? Get(string key) => _values.GetValueOrDefault(key);
        public void Set(string key, string value) { _values[key] = value; Changed?.Invoke(); }
        public void Clear(string key) { if (_values.Remove(key)) Changed?.Invoke(); }
        public event Action? Changed;
    }

    private readonly Context _context = new();
    private readonly NoteWithDroppedValues _api = new();

    public DroppedValueInlineEditorTests()
    {
        Services.AddSingleton<IStudioPanels>(new Panels());
        Services.AddSingleton<IPageContext>(_context);
        Services.AddSingleton<IModuleDialogs>(new EditorDialogs());
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private async Task<(StudioSession Session, IRenderedComponent<ValueEditorHost> Host, string Token)> OpenAsync()
    {
        var session = await _api.OpenAsync();
        (await session.CheckAsync()).ShouldBeTrue(session.Error);
        var cut = Render<ValueEditorHost>(p => p.Add(h => h.Session, session).Add(h => h.ContentId, Note));
        string token = "";
        cut.WaitForAssertion(() =>
        {
            using var request = JsonDocument.Parse(_context.Get(NodeEditorKeys.Request).ShouldNotBeNull());
            token = request.RootElement.GetProperty("token").GetString()!;
        });
        return (session, cut, token);
    }

    /// <summary>Problems shows exactly the check of the note: the last Check's other finding of it is gone.</summary>
    private static void ShowsTheValuesThatStay(StudioSession session)
    {
        session.Problems.Select(p => p.Message).Order(StringComparer.Ordinal)
            .ShouldBe([NoteWithDroppedValues.NoValue("byline"), NoteWithDroppedValues.NoValue("kicker")]);
        session.Problems.Select(p => session.DroppedValueOf(p)?.Key).Order(StringComparer.Ordinal).ShouldBe(["byline", "kicker"]);
    }

    [Fact]
    public async Task While_values_are_typed_the_problems_of_the_values_that_stay_are_there()
    {
        var (session, cut, token) = await OpenAsync();

        await cut.InvokeAsync(() => _context.Set(NodeEditorKeys.Draft, JsonSerializer.Serialize(new
        {
            token, content = new { text = "Still typing" }, style = new { }
        })));

        cut.WaitForAssertion(() => _api.Checks.ShouldNotBeEmpty());
        cut.WaitForAssertion(() => ShowsTheValuesThatStay(session));
    }

    [Fact]
    public async Task After_an_Apply_the_values_and_their_problems_are_still_there()
    {
        var (session, cut, token) = await OpenAsync();

        await cut.InvokeAsync(() => _context.Set(NodeEditorKeys.Apply, JsonSerializer.Serialize(new
        {
            token, n = 1, field = "block.note", version = 2, nodeId = NoteWithDroppedValues.Node,
            content = new { text = "From Properties" }, style = new { }
        })));

        // The host clears the answer once the save is over.
        cut.WaitForAssertion(() => _context.Get(NodeEditorKeys.Apply).ShouldBeNull());
        var sent = _api.Saves.ShouldHaveSingleItem().GetProperty("values");
        JsonElement.DeepEquals(sent, JsonSerializer.SerializeToElement(new { text = "From Properties" })).ShouldBeTrue(sent.GetRawText());
        session.DroppedValuesOf(Note).Select(d => d.Key).ShouldBe(["kicker", "byline"]);
        ShowsTheValuesThatStay(session);
    }
}

/// <summary>
/// The studio's own values form (what Properties shows without DynamicFields' editor), with a value typed and not applied
/// while somebody else takes out a value the content's field no longer has. The form loaded that value and sends back what
/// it loaded, so it has to let go of it too, or no Apply goes through and only Cancel gets out, without the typing.
/// </summary>
public sealed class DroppedValueRemovedWhileTypingTests : BunitContext
{
    private const string Note = NoteWithDroppedValues.Note;
    private const string SomeoneChanged = "Someone changed this content in Content meanwhile; it is reloaded. Edit it again.";

    private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;
    private readonly IModuleDialogs _dialogs = Substitute.For<IModuleDialogs>();
    private readonly NoteWithDroppedValues _api = new();
    private StudioSession _session = null!;
    private IRenderedComponent<ContentValuesForm> _form = null!;

    public DroppedValueRemovedWhileTypingTests()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("en");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(Substitute.For<IPageContext>());
        Services.AddSingleton(_dialogs);
    }

    protected override ValueTask DisposeAsyncCore()
    {
        CultureInfo.CurrentUICulture = _culture;
        return base.DisposeAsyncCore();
    }

    private async Task TypeAsync(string text, string culture = "en")
    {
        _api.Culture = culture;
        _session = await _api.OpenAsync();
        _form = Render<ContentValuesForm>(p => p.Add(f => f.Session, _session).Add(f => f.ContentId, Note));
        _form.Find("input[id$='-text']").Input(text);
    }

    private string? Typed => _form.Find("input[id$='-text']").GetAttribute("value");

    /// <summary>Properties renders the form again whenever the session changed.</summary>
    private void RenderAgain() => _form.Render(p => p.Add(f => f.ContentId, Note));

    /// <summary>The studio hears that the content changed.</summary>
    private async Task ReadAgainAsync()
    {
        await _form.InvokeAsync(() => _session.ReloadPostAsync());
        _session.Error.ShouldBeNull();
        RenderAgain();
    }

    private void SomebodyRemovesTheKicker()
    {
        _api.Values.Remove("kicker");
        _api.Arabic.Remove("kicker"); // Content drops its translations with it
        _api.Revision++;
    }

    private async Task ApplyAsync()
    {
        await _form.Find(".cd-pg__actions .mud-button-filled").ClickAsync(new());
        RenderAgain();
    }

    private static void Same(JsonElement actual, object expected) =>
        JsonElement.DeepEquals(actual, JsonSerializer.SerializeToElement(expected)).ShouldBeTrue(actual.GetRawText());

    [Theory]
    [InlineData("en", "New body", "Body")]
    [InlineData("ar", "نص جديد", "النص")]
    public async Task What_is_typed_is_applied_without_the_value_somebody_else_removed(string culture, string typed, string shown)
    {
        await TypeAsync(typed, culture);
        SomebodyRemovesTheKicker();
        await ReadAgainAsync();
        Typed.ShouldBe(typed);

        await ApplyAsync();

        _session.Error.ShouldBeNull();
        var sent = _api.Saves.ShouldHaveSingleItem();
        Same(sent.GetProperty("values"), new { text = typed, byline = "Mona" });
        Same(sent.GetProperty("before"), new { text = shown, byline = "Mona" });
    }

    /// <summary>The server answers that the content changed, the studio reads the post again, and the typing is still there.</summary>
    [Theory]
    [InlineData("en", "New body")]
    [InlineData("ar", "نص جديد")]
    public async Task An_Apply_before_the_studio_heard_of_the_removal_is_saved_by_the_next_one(string culture, string typed)
    {
        await TypeAsync(typed, culture);
        SomebodyRemovesTheKicker();

        await ApplyAsync();
        _session.Error.ShouldBe(SomeoneChanged);
        Typed.ShouldBe(typed);

        await ApplyAsync();

        _session.Error.ShouldBeNull();
        _api.Saves.Count.ShouldBe(2);
        (culture == "ar" ? _api.Arabic : _api.Values)["text"].ShouldBe(typed);
        _api.Values.ContainsKey("kicker").ShouldBeFalse();
    }

    [Fact]
    public async Task So_is_the_answer_of_an_editor_dialog_that_was_open_meanwhile()
    {
        var answer = new TaskCompletionSource<DialogResult>();
        _dialogs.IsAvailable(ContentValuesForm.EditorDialog).Returns(true);
        _dialogs.ShowAsync(default!, default, default, default).ReturnsForAnyArgs(answer.Task);
        await TypeAsync("Typed in the form");

        var editing = _form.Find(".cd-pg__wide-button").ClickAsync(new());
        SomebodyRemovesTheKicker();
        await ReadAgainAsync();
        answer.SetResult(DialogResult.Ok(new { content = new { text = "From the dialog" }, style = new { } }));
        await editing;

        _session.Error.ShouldBeNull();
        _api.Values["text"].ShouldBe("From the dialog");
    }

    [Fact]
    public async Task Cancel_still_drops_the_typing()
    {
        await TypeAsync("New body");
        SomebodyRemovesTheKicker();
        await ReadAgainAsync();

        _form.Find(".cd-pg__actions .mud-button-text").Click();

        Typed.ShouldBe("Body");
        _form.Find(".cd-pg__actions .mud-button-filled").HasAttribute("disabled").ShouldBeTrue();
    }

    /// <summary>Only the removal is taken over: what somebody changed besides is theirs, and an Apply does not save over it.</summary>
    [Theory]
    [InlineData("text")] // a value the field has
    [InlineData("byline")] // another value it no longer has
    public async Task Nothing_is_saved_over_what_somebody_changed_besides(string key)
    {
        await TypeAsync("New body");
        SomebodyRemovesTheKicker();
        _api.Values[key] = "Somebody else's";
        await ReadAgainAsync();

        await ApplyAsync();
        _session.Error.ShouldBe(SomeoneChanged);
        await ApplyAsync();

        _session.Error.ShouldBe(SomeoneChanged);
        _api.Values[key].ShouldBe("Somebody else's");
        Typed.ShouldBe("New body");
    }

    /// <summary>On another version of its field, what the content's field no longer has is another question.</summary>
    [Fact]
    public async Task Nor_when_the_content_moved_to_another_version_of_its_field()
    {
        await TypeAsync("New body");
        SomebodyRemovesTheKicker();
        _api.FieldVersion = 3;
        await ReadAgainAsync();

        await ApplyAsync();

        _session.Error.ShouldBe(SomeoneChanged);
        _api.Values["text"].ShouldBe("Body");
    }
}

/// <summary>What the editor sees of it: the values in Properties, the button on the Problems row, and the confirmation.</summary>
public sealed class DroppedValueUiTests : BunitContext
{
    private const string Note = NoteWithDroppedValues.Note;

    private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;
    private readonly NoteWithDroppedValues _api = new();

    public DroppedValueUiTests()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("en");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(Substitute.For<IPageContext>());
        Services.AddSingleton(Substitute.For<IModuleDialogs>());
    }

    protected override ValueTask DisposeAsyncCore()
    {
        CultureInfo.CurrentUICulture = _culture;
        return base.DisposeAsyncCore();
    }

    private IRenderedComponent<DroppedValuesSection> Section(StudioSession session) =>
        Render<DroppedValuesSection>(p => p.Add(s => s.Session, session).Add(s => s.ContentId, Note));

    private static string?[] Listed(IRenderedComponent<DroppedValuesSection> cut) =>
        [.. cut.FindAll("[data-cd='dropped-value']").Select(e => e.GetAttribute("data-key"))];

    private static void Ask(IRenderedComponent<DroppedValuesSection> cut, string key) =>
        cut.Find($"[data-cd='dropped-value'][data-key='{key}'] [data-cd='remove-value']").Click();

    [Fact]
    public async Task Properties_names_each_value_and_what_it_holds()
    {
        var cut = Section(await _api.OpenAsync());

        Listed(cut).ShouldBe(["kicker", "byline"]);
        cut.Find("[data-cd='dropped-value'][data-key='kicker']").TextContent.ShouldContain("Old kicker");
        cut.Find("[data-cd='dropped-value'][data-key='byline']").TextContent.ShouldContain("Mona");
        cut.Markup.ShouldContain("Values the field no longer has");
    }

    [Fact]
    public async Task A_content_that_holds_only_its_fields_values_shows_nothing()
    {
        _api.Values.Remove("kicker");
        _api.Values.Remove("byline");

        Section(await _api.OpenAsync()).Markup.Trim().ShouldBeEmpty();
    }

    [Fact]
    public async Task Remove_asks_first_with_what_the_value_holds_and_its_translations()
    {
        var cut = Section(await _api.OpenAsync());

        Ask(cut, "kicker");

        var ask = cut.Find("[data-cd='remove-value-ask']").TextContent;
        ask.ShouldContain("Remove the value “kicker”?");
        ask.ShouldContain("Old kicker");
        ask.ShouldContain("العنوان القديم");
        ask.ShouldContain("It is taken out of the content with its translations, in every post that uses the content.");
        _api.Removals.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_value_without_translations_does_not_speak_of_them()
    {
        var cut = Section(await _api.OpenAsync());

        Ask(cut, "byline");

        var ask = cut.Find("[data-cd='remove-value-ask']").TextContent;
        ask.ShouldContain("It is taken out of the content, in every post that uses the content.");
        ask.ShouldNotContain("translations");
    }

    [Theory]
    [InlineData("accepted", true)]
    [InlineData("draft", false)]
    public async Task An_accepted_content_is_said_to_go_back_to_the_desk(string stage, bool said)
    {
        _api.Stage = stage;
        var cut = Section(await _api.OpenAsync());

        Ask(cut, "kicker");

        cut.Find("[data-cd='remove-value-ask']").TextContent.Contains("The content goes back to the Desk: it has to be accepted again.").ShouldBe(said);
    }

    [Fact]
    public async Task Cancel_removes_nothing()
    {
        var cut = Section(await _api.OpenAsync());
        Ask(cut, "kicker");

        cut.Find("[data-cd='remove-value-cancel']").Click();

        cut.FindAll("[data-cd='remove-value-ask']").ShouldBeEmpty();
        _api.Removals.ShouldBeEmpty();
    }

    [Fact]
    public async Task Confirming_takes_that_value_out()
    {
        var session = await _api.OpenAsync();
        var cut = Section(session);
        Ask(cut, "kicker");

        cut.Find("[data-cd='remove-value-confirm']").Click();

        cut.WaitForAssertion(() => _api.Removals.ShouldHaveSingleItem().GetProperty("key").GetString().ShouldBe("kicker"));
        cut.WaitForAssertion(() => session.DroppedValuesOf(Note).Select(d => d.Key).ShouldBe(["byline"]));
        cut.Render(p => p.Add(s => s.ContentId, Note));
        Listed(cut).ShouldBe(["byline"]);
    }

    [Fact]
    public async Task The_revision_sent_is_the_one_the_question_was_asked_about()
    {
        var session = await _api.OpenAsync();
        var cut = Section(session);
        Ask(cut, "kicker");
        _api.Revision = 4;
        await cut.InvokeAsync(() => session.ReloadPostAsync());

        cut.Find("[data-cd='remove-value-confirm']").Click();

        cut.WaitForAssertion(() => _api.Removals.ShouldHaveSingleItem().GetProperty("revision").GetInt32().ShouldBe(3));
    }

    [Fact]
    public async Task While_the_values_may_not_be_changed_the_button_is_disabled_and_says_why()
    {
        _api.Lock = new { holderId = "w2", holderName = "Sara", expiresAt = DateTimeOffset.UtcNow.AddMinutes(30), mine = false };
        var cut = Section(await _api.OpenAsync());

        var row = cut.Find("[data-cd='dropped-value'][data-key='kicker']");
        row.QuerySelector("[data-cd='remove-value']")!.HasAttribute("disabled").ShouldBeTrue();
        row.QuerySelector("[data-cd='remove-value-why']")!.TextContent.ShouldContain("Sara");
    }

    [Fact]
    public async Task The_texts_are_in_Arabic_too()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("ar");
        string[] texts =
        [
            "Values the field no longer has",
            "Content does not send this content for review, or publish its post, while it holds a value its field no longer has. Saving the values keeps them.",
            "Remove the value…", "Remove the value “{0}”?", "Remove the value", "It holds", "Translation ({0})", "(empty)",
            "It is taken out of the content, in every post that uses the content.",
            "It is taken out of the content with its translations, in every post that uses the content.",
            "The content goes back to the Desk: it has to be accepted again.",
            "A published page keeps it until its post is published again. Content keeps it in the content's earlier revisions.",
            "Apply or cancel your changes to this content's values first.",
            "This value is not there any more.",
            "Someone changed this content in Content meanwhile; it is reloaded. Look at the value again.",
            "Content refused to remove the value: see Problems.",
            "The value is removed."
        ];
        texts.Where(t => ModuleTexts.L[t].ResourceNotFound).ShouldBeEmpty();

        var cut = Section(await _api.OpenAsync());
        cut.Markup.ShouldContain("قيم لم تعد في الحقل");
    }

    [Fact]
    public async Task Problems_offers_it_on_the_rows_about_such_values_and_the_click_does_not_select_the_content()
    {
        var session = await _api.OpenAsync();
        (await session.CheckAsync()).ShouldBeTrue(session.Error);
        StudioSessions.Add(session);
        try
        {
            var cut = Render<ProblemsPanel>(p => p.Add(t => t.Context,
                new ContributionContext("contentdesigner.pane", StudioKeys.Post, NoteWithDroppedValues.Post.ToString(CultureInfo.InvariantCulture))));
            cut.FindAll(".cd-problem").Count.ShouldBe(3);
            var about = cut.FindAll(".cd-problem").Single(row => row.TextContent.Contains("About a value the field has."));
            about.QuerySelectorAll("[data-cd='remove-value']").ShouldBeEmpty();
            cut.FindAll("[data-cd='remove-value']").Count.ShouldBe(2);

            cut.FindAll(".cd-problem").Single(row => row.TextContent.Contains(NoteWithDroppedValues.NoValue("kicker")))
                .QuerySelector("[data-cd='remove-value']")!.Click();

            session.Selected.ShouldBeNull();
            cut.Find("[data-cd='remove-value-ask']").TextContent.ShouldContain("Old kicker");
        }
        finally { StudioSessions.Remove(session); }
    }
}
