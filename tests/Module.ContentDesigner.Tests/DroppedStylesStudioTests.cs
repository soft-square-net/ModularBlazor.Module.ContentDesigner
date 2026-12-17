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
/// The module's API with one note: its field has the value Text and the style "tone", and Content also holds the styles
/// "bleed" and "span" for it. A values save keeps those, as the server does, the checks find each of them, and a removal
/// takes one out.
/// </summary>
internal sealed class NoteWithDroppedStyles : HttpMessageHandler
{
    public const int Post = 7432; // not the post other tests' panels look up: the open sessions are shared
    public const string Note = "11111111-1111-1111-1111-111111111111";
    public const string Node = "n-1";

    public Dictionary<string, JsonElement> Values { get; private set; } = Parse("""{"text":"Body"}""");
    public Dictionary<string, JsonElement> Style { get; private set; } = Parse("""{"tone":"calm","bleed":"full","span":{"base":"full","md":"half"}}""");
    public int Revision { get; set; } = 3;
    public string Stage { get; set; } = "draft";
    public object? Lock { get; set; }
    /// <summary>False: DynamicFields answered without the field's list of styles, so the workspace names no style as dropped.</summary>
    public bool ListsStyles { get; set; } = true;
    public HttpStatusCode RemoveAnswer { get; set; } = HttpStatusCode.OK;
    public object[] RemoveProblems { get; set; } = [];
    public List<JsonElement> Removals { get; } = [];
    public List<JsonElement> Saves { get; } = [];
    public List<JsonElement> Checks { get; } = [];
    public List<string> Calls { get; } = [];

    public static string NoStyle(string key) => $"'block.note' has no style '{key}'.";

    public static Dictionary<string, JsonElement> Parse(string json) => JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

    /// <summary>What Content holds as the note's style, in place of the usual.</summary>
    public void Holds(string style) => Style = Parse(style);

    /// <summary>What Content holds as the note's values, in place of the usual.</summary>
    public void HoldsValues(string values) => Values = Parse(values);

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

    private static bool FieldValue(string key) => key == "text";

    private static bool FieldStyle(string key) => key == "tone";

    private object Workspace()
    {
        object[] dropped = [.. Values.Where(v => !FieldValue(v.Key)).Select(v => new { key = v.Key, value = v.Value })];
        object[] droppedStyles = [.. Style.Where(s => ListsStyles && !FieldStyle(s.Key)).Select(s => new { key = s.Key, value = s.Value })];
        return new
        {
            post = new { id = Post, publicId = "pub", title = "A post", kind = "post.news", kindVersion = 1, version = 1 },
            contents = new[]
            {
                new
                {
                    contentId = Note, nodeId = Node, fieldKey = "block.note", fieldVersion = 2, stage = Stage, revision = Revision,
                    @lock = Lock, dropped = dropped.Length == 0 ? null : dropped, droppedStyles = droppedStyles.Length == 0 ? null : droppedStyles
                }
            },
            document = new
            {
                kind = "post.news", title = "A post", culture = "en", direction = "ltr", root = new { headline = "A post" },
                contents = new[] { new { id = Note, nodeId = Node, fieldKey = "block.note", fieldVersion = 2, content = Values, style = Style } }
            },
            kindValues = Array.Empty<object>(),
            blockFields = new Dictionary<string, object[]> { ["block.note"] = [new { key = "text", label = "Text", kind = "Text" }] },
            fieldStyles = new Dictionary<string, object> { ["block.note"] = new { tone = new[] { "calm", "loud" } } },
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
        new { severity = "Error", code = "content", issueCode = "unknown-style", path, message = NoStyle(key), nodeId = Node };

    /// <summary>What the server stores of what a values save sent: what came, and what the field dropped as it was held.</summary>
    private static Dictionary<string, JsonElement> Stored(JsonElement sent, Dictionary<string, JsonElement> held, Func<string, bool> defined)
    {
        var stored = sent.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
        foreach (var dropped in held.Where(p => !defined(p.Key))) stored[dropped.Key] = dropped.Value;
        return stored;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var path = request.RequestUri!.AbsolutePath;
        async Task<JsonElement> Body() => JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement.Clone();
        if (path.EndsWith($"/contents/{Note}/style/remove", StringComparison.Ordinal))
        {
            Calls.Add("remove");
            var sent = await Body();
            Removals.Add(sent);
            if (RemoveAnswer != HttpStatusCode.OK) return Json(new { status = (int)RemoveAnswer, detail = "No.", problems = RemoveProblems }, RemoveAnswer);
            Style.Remove(sent.GetProperty("key").GetString()!);
            Revision++;
            return Json(Workspace());
        }
        if (path.EndsWith("/values", StringComparison.Ordinal))
        {
            Calls.Add("save");
            var sent = await Body();
            Saves.Add(sent);
            Values = Stored(sent.GetProperty("values"), Values, FieldValue);
            if (sent.TryGetProperty("style", out var style) && style.ValueKind == JsonValueKind.Object) Style = Stored(style, Style, FieldStyle);
            Revision++;
            return Json(Workspace());
        }
        if (path.EndsWith("/check-node", StringComparison.Ordinal))
        {
            Calls.Add("check");
            var sent = await Body();
            Checks.Add(sent);
            var held = sent.TryGetProperty("style", out var style) && style.ValueKind == JsonValueKind.Object
                ? style.EnumerateObject().Select(p => p.Name).Where(k => !FieldStyle(k)).ToArray()
                : [];
            return Json(new { problems = held.Select(k => Finding("/style/" + k, k)).ToArray() });
        }
        if (path.EndsWith("/design/check", StringComparison.Ordinal))
            return Json(new
            {
                valid = false, errors = 3, warnings = 0, ampCssLimit = 75000,
                problems = Style.Keys.Where(k => !FieldStyle(k)).Select(k => Finding("/children/0/style/" + k, k))
                    .Append(new { severity = "Error", code = "content", issueCode = "style-value", path = "/children/0/style/tone", message = "About a style the field has.", nodeId = Node })
                    .ToArray()
            });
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
/// A style Content holds for a content while the content's field no longer has it: Content refuses review and publishing
/// while it is there, and a values save keeps it. The studio names it and takes it out with a request of its own.
/// </summary>
public sealed class DroppedStyleSessionTests
{
    private const string Note = NoteWithDroppedStyles.Note;
    private const string Node = NoteWithDroppedStyles.Node;

    private readonly NoteWithDroppedStyles _api = new();

    private static string[] Keys(StudioSession session) => [.. session.DroppedStylesOf(Note).Select(d => d.Key)];

    private static string[] Messages(StudioSession session) => [.. session.Problems.Select(p => p.Message).Order(StringComparer.Ordinal)];

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static void Same(JsonElement actual, string expected) =>
        JsonElement.DeepEquals(actual, JsonDocument.Parse(expected).RootElement).ShouldBeTrue(actual.GetRawText());

    [Fact]
    public async Task The_studio_names_the_styles_a_contents_field_no_longer_has()
    {
        var session = await _api.OpenAsync();

        Keys(session).ShouldBe(["bleed", "span"]);
        session.DroppedValuesOf(Note).ShouldBeEmpty();
        session.RemovalBlockedReason(Note).ShouldBeNull();
    }

    [Fact]
    public async Task A_style_is_removed_by_a_request_of_its_own()
    {
        var session = await _api.OpenAsync();
        var saved = 0;
        session.PageSaved += () => saved++;

        (await session.RemoveDroppedStyleAsync(Note, "bleed", 3)).ShouldBeTrue(session.Error);

        var sent = _api.Removals.ShouldHaveSingleItem();
        sent.GetProperty("key").GetString().ShouldBe("bleed");
        sent.GetProperty("revision").GetInt32().ShouldBe(3);
        sent.GetProperty("culture").GetString().ShouldBe("en");
        Same(sent.GetProperty("before"), """{"tone":"calm","bleed":"full","span":{"base":"full","md":"half"}}""");
        _api.Calls.ShouldNotContain("save");
        Keys(session).ShouldBe(["span"]);
        saved.ShouldBe(1);
    }

    [Fact]
    public async Task The_styles_finding_of_the_last_Check_goes_and_the_other_ones_stay()
    {
        var session = await _api.OpenAsync();
        await session.CheckAsync();
        Messages(session).ShouldContain(NoteWithDroppedStyles.NoStyle("bleed"));

        (await session.RemoveDroppedStyleAsync(Note, "bleed", 3)).ShouldBeTrue(session.Error);

        Messages(session).ShouldBe([NoteWithDroppedStyles.NoStyle("span")]);
    }

    /// <summary>A removal leaves the values as they were, so a check of those values would still seem to hold.</summary>
    [Fact]
    public async Task A_check_of_the_content_made_while_the_style_was_there_is_made_again()
    {
        var session = await _api.OpenAsync();
        await session.CheckValuesAsync(Note, Json(new { text = "Body" }), now: true);
        Messages(session).ShouldBe([NoteWithDroppedStyles.NoStyle("bleed"), NoteWithDroppedStyles.NoStyle("span")]);

        (await session.RemoveDroppedStyleAsync(Note, "bleed", 3)).ShouldBeTrue(session.Error);

        _api.Checks.Count.ShouldBe(2);
        Messages(session).ShouldBe([NoteWithDroppedStyles.NoStyle("span")]);
    }

    [Fact]
    public async Task What_Content_refused_about_the_style_goes_with_it_and_not_what_it_refused_about_a_value_of_that_name()
    {
        var session = await _api.OpenAsync();
        session.Refusals.Add(null,
        [
            new ContentRefusal(null, Node, "publish", "/children/0/style/bleed", "The post holds a bleed.", "unknown-style"),
            new ContentRefusal(null, Node, "publish", "/children/0/style/span", "The post holds a span.", "unknown-style"),
            new ContentRefusal(null, Node, "publish", "/children/0/content/bleed", "The post holds a value called bleed.", "unknown-value")
        ]);

        (await session.RemoveDroppedStyleAsync(Note, "bleed", 3)).ShouldBeTrue(session.Error);

        session.Refusals.All.Select(r => r.Message).ShouldBe(["The post holds a span.", "The post holds a value called bleed."]);
    }

    [Fact]
    public async Task A_content_changed_meanwhile_is_read_again_and_nothing_is_removed()
    {
        var session = await _api.OpenAsync();
        _api.RemoveAnswer = HttpStatusCode.Conflict;

        (await session.RemoveDroppedStyleAsync(Note, "bleed", 3)).ShouldBeFalse();

        session.Error.ShouldBe("Someone changed this content in Content meanwhile; it is reloaded. Look at the style again.");
        _api.Calls.ShouldContain("workspace");
        Keys(session).ShouldBe(["bleed", "span"]);
    }

    [Fact]
    public async Task What_Content_refused_the_removal_for_shows_in_Problems()
    {
        var session = await _api.OpenAsync();
        _api.RemoveAnswer = HttpStatusCode.UnprocessableEntity;
        _api.RemoveProblems = [new { path = "/content/text", message = "Text is required.", nodeId = Node }];

        (await session.RemoveDroppedStyleAsync(Note, "bleed", 3)).ShouldBeFalse();

        session.Error.ShouldBe("Content refused to remove the style: see Problems.");
        session.Refusals.Of(Note).Select(r => r.Message).ShouldBe(["Text is required."]);
    }

    [Fact]
    public async Task A_content_Content_does_not_let_the_caller_change_is_read_only_from_then_on()
    {
        var session = await _api.OpenAsync();
        _api.RemoveAnswer = HttpStatusCode.Forbidden;

        (await session.RemoveDroppedStyleAsync(Note, "bleed", 3)).ShouldBeFalse();

        session.CanEditValues(Note).ShouldBeFalse();
        session.RemovalBlockedReason(Note).ShouldBe("Content does not let you change this content.");
        (await session.RemoveDroppedStyleAsync(Note, "bleed", 3)).ShouldBeFalse();
        _api.Removals.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Nothing_is_asked_for_while_someone_else_holds_the_content()
    {
        _api.Lock = new { holderId = "w2", holderName = "Sara", expiresAt = DateTimeOffset.UtcNow.AddMinutes(30), mine = false };
        var session = await _api.OpenAsync();

        session.RemovalBlockedReason(Note).ShouldNotBeNull().ShouldContain("Sara");
        (await session.RemoveDroppedStyleAsync(Note, "bleed", 3)).ShouldBeFalse();

        _api.Removals.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("shadow")] // Content does not hold it
    [InlineData("tone")] // the field has it
    [InlineData("text")] // a value, not a style
    public async Task Nothing_is_asked_for_a_style_that_is_not_one_of_them(string key)
    {
        var session = await _api.OpenAsync();

        (await session.RemoveDroppedStyleAsync(Note, key, 3)).ShouldBeFalse();

        session.Error.ShouldBe("This style is not there any more.");
        _api.Removals.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_style_changed_and_not_applied_comes_first()
    {
        var session = await _api.OpenAsync();
        await session.CheckValuesAsync(Note, Json(new { text = "Body" }), Json(new { tone = "loud" }));

        session.RemovalBlockedReason(Note).ShouldBe("Apply or cancel your changes to this content's values first.");
        (await session.RemoveDroppedStyleAsync(Note, "bleed", 3)).ShouldBeFalse();
        _api.Removals.ShouldBeEmpty();

        session.DropDraftCheck(Note);
        session.RemovalBlockedReason(Note).ShouldBeNull();
    }

    [Fact]
    public async Task Values_typed_and_not_applied_come_first()
    {
        var session = await _api.OpenAsync();

        await session.CheckValuesAsync(Note, Json(new { text = "Body, still typing" }), Json(new { tone = "calm" }));

        session.RemovalBlockedReason(Note).ShouldBe("Apply or cancel your changes to this content's values first.");
    }

    [Fact]
    public async Task Changing_the_style_back_is_not_typing()
    {
        var session = await _api.OpenAsync();
        await session.CheckValuesAsync(Note, Json(new { text = "Body" }), Json(new { tone = "loud" }));

        await session.CheckValuesAsync(Note, Json(new { text = "Body" }), Json(new { tone = "calm" }));

        session.RemovalBlockedReason(Note).ShouldBeNull();
    }

    /// <summary>DynamicFields' editor builds its style from the field's, so what it sends leaves these styles out.</summary>
    [Fact]
    public async Task An_editors_style_that_only_leaves_those_out_is_not_typing()
    {
        var session = await _api.OpenAsync();

        await session.CheckValuesAsync(Note, Json(new { text = "Body" }), Json(new { tone = "calm" }));

        session.RemovalBlockedReason(Note).ShouldBeNull();
    }

    /// <summary>The editor's answer lacks them, and a save keeps them: what is checked is what will be saved.</summary>
    [Fact]
    public async Task An_editors_style_is_checked_with_the_styles_that_stay()
    {
        var session = await _api.OpenAsync();

        await session.CheckValuesAsync(Note, Json(new { text = "Body, still typing" }), Json(new { tone = "loud" }));

        Same(_api.Checks.ShouldHaveSingleItem().GetProperty("style"), """{"tone":"loud","bleed":"full","span":{"base":"full","md":"half"}}""");
        Messages(session).ShouldBe([NoteWithDroppedStyles.NoStyle("bleed"), NoteWithDroppedStyles.NoStyle("span")]);
    }

    [Theory]
    [InlineData("unknown-style", Node, "/children/0/style/bleed", "bleed")] // the Check, and a refused publish
    [InlineData("unknown-style", Node, "/style/span", "span")] // the check of the content alone
    [InlineData(null, Node, "/style/bleed", "bleed")] // Content's feed names no code
    [InlineData("unknown-style", Node, "/style/tone", null)] // a style the field has
    [InlineData("unknown-style", Node, "/style/shadow", null)] // not one Content holds
    [InlineData("unknown-style", "n-other", "/children/0/style/bleed", null)] // another node
    [InlineData("unknown-style", null, "/children/0/style/bleed", null)] // no node known
    [InlineData("style-value", Node, "/style/bleed", null)] // another problem
    [InlineData("unknown-value", Node, "/style/bleed", null)] // a problem about a value
    [InlineData(null, Node, "/content/bleed", null)] // the place of a value of that name
    [InlineData("unknown-style", Node, "/style/span/md", null)] // inside a style
    [InlineData("unknown-style", Node, "/children/0", null)] // the node itself
    public async Task A_problem_about_such_a_style_offers_its_removal(string? code, string? node, string path, string? offered)
    {
        var session = await _api.OpenAsync();
        var finding = new StudioProblem(new DesignProblem { Code = "content", IssueCode = code, Path = path, Message = "m", NodeId = node }, null, node, "m");
        var refusal = new StudioProblem(null, new ContentRefusal(null, node, "publish", path, "m", code), node, "m");

        session.DroppedStyleOf(finding)?.Key.ShouldBe(offered);
        (session.DroppedStyleOf(finding) is null).ShouldBe(offered is null);
        session.DroppedStyleOf(refusal)?.Key.ShouldBe(offered);
        (session.DroppedStyleOf(refusal) is null).ShouldBe(offered is null);
    }

    [Theory]
    [InlineData("a/b", "/style/a~1b")]
    [InlineData("a~b", "/style/a~0b")]
    [InlineData("a~1b", "/style/a~01b")]
    public async Task A_key_is_found_by_its_escaped_path(string key, string path)
    {
        _api.Style[key] = JsonSerializer.SerializeToElement("odd");
        var session = await _api.OpenAsync();

        session.DroppedStyleOf(new StudioProblem(null, new ContentRefusal(null, Node, "publish", path, "m"), Node, "m"))
            .ShouldBe((Note, key));
    }

    [Fact]
    public async Task A_value_and_a_style_of_one_name_are_named_apart()
    {
        _api.HoldsValues("""{"text":"Body","bleed":"a value"}""");
        var session = await _api.OpenAsync();
        StudioProblem At(string path) => new(null, new ContentRefusal(null, Node, "publish", path, "m"), Node, "m");

        session.DroppedValuesOf(Note).Select(d => (d.Key, d.Value.GetString())).ShouldBe([("bleed", "a value")]);
        session.DroppedStylesOf(Note).Single(d => d.Key == "bleed").Value.GetString().ShouldBe("full");
        session.DroppedValueOf(At("/content/bleed")).ShouldBe((Note, "bleed"));
        session.DroppedStyleOf(At("/content/bleed")).ShouldBeNull();
        session.DroppedStyleOf(At("/style/bleed")).ShouldBe((Note, "bleed"));
        session.DroppedValueOf(At("/style/bleed")).ShouldBeNull();
    }

    // ───────────── a values save through DynamicFields' dialog ─────────────

    /// <summary>
    /// The dialog answers with the field's own styles. That is what the values save carries, the server keeps the rest
    /// (the server's tests), and Problems goes on naming what was kept, with its removal.
    /// </summary>
    [Fact]
    public async Task After_a_save_from_the_editor_dialog_the_styles_and_their_problems_are_still_there()
    {
        var session = await _api.OpenAsync();
        var dialogs = new EditorDialogs { Answer = _ => DialogResult.Ok(new { content = new { text = "From the dialog" }, style = new { tone = "loud" } }) }
            .WithDynamicFields();

        (await session.OpenValueEditorAsync(dialogs, Note)).ShouldBeTrue(session.Error);

        Same(_api.Saves.ShouldHaveSingleItem().GetProperty("style"), """{"tone":"loud"}""");
        Same(_api.Checks.ShouldHaveSingleItem().GetProperty("style"), """{"tone":"loud","bleed":"full","span":{"base":"full","md":"half"}}""");
        Keys(session).ShouldBe(["bleed", "span"]);
        Messages(session).ShouldBe([NoteWithDroppedStyles.NoStyle("bleed"), NoteWithDroppedStyles.NoStyle("span")]);
        session.Problems.Select(p => session.DroppedStyleOf(p)?.Key).Order(StringComparer.Ordinal).ShouldBe(["bleed", "span"]);
    }

    // ───────────── a style somebody else removes ─────────────

    /// <summary>The values are as they were, so they do not say that a check made with the style is old.</summary>
    [Theory]
    [InlineData(null)] // the check takes the content's own style
    [InlineData("""{"tone":"loud"}""")] // the check takes an editor's, which leaves those out
    public async Task The_problem_of_a_style_somebody_else_removed_goes_with_it(string? editors)
    {
        var session = await _api.OpenAsync();
        var style = editors is null ? (JsonElement?)null : JsonDocument.Parse(editors).RootElement.Clone();
        await session.CheckValuesAsync(Note, Json(new { text = "Body" }), style, now: true);
        Messages(session).ShouldBe([NoteWithDroppedStyles.NoStyle("bleed"), NoteWithDroppedStyles.NoStyle("span")]);

        _api.Style.Remove("bleed");
        (await session.ReloadPostAsync()).ShouldBeTrue(session.Error);

        Keys(session).ShouldBe(["span"]);
        Messages(session).ShouldBe([NoteWithDroppedStyles.NoStyle("span")]);
        session.Problems.Select(p => session.DroppedStyleOf(p)?.Key).ShouldBe(["span"]);
    }

    [Fact]
    public async Task So_does_a_problem_the_last_Check_found()
    {
        var session = await _api.OpenAsync();
        (await session.CheckAsync()).ShouldBeTrue(session.Error);
        Messages(session).ShouldBe([NoteWithDroppedStyles.NoStyle("bleed"), NoteWithDroppedStyles.NoStyle("span"), "About a style the field has."]);

        _api.Style.Remove("bleed");
        (await session.ReloadPostAsync()).ShouldBeTrue(session.Error);

        Messages(session).ShouldBe([NoteWithDroppedStyles.NoStyle("span"), "About a style the field has."]);
    }

    /// <summary>A check of values that changed since stops holding, and the last Check's findings of the content show again.</summary>
    [Fact]
    public async Task The_last_Check_does_not_bring_the_problem_back_when_the_values_changed_too()
    {
        var session = await _api.OpenAsync();
        (await session.CheckAsync()).ShouldBeTrue(session.Error);
        await session.CheckValuesAsync(Note, Json(new { text = "Body" }), now: true);
        Messages(session).ShouldBe([NoteWithDroppedStyles.NoStyle("bleed"), NoteWithDroppedStyles.NoStyle("span")]);

        _api.Style.Remove("bleed");
        _api.HoldsValues("""{"text":"Somebody else's"}""");
        (await session.ReloadPostAsync()).ShouldBeTrue(session.Error);

        Messages(session).ShouldBe([NoteWithDroppedStyles.NoStyle("span"), "About a style the field has."]);
    }

    /// <summary>A style the field does not have and Content never held: its problem is about what is not saved yet.</summary>
    [Fact]
    public async Task The_problem_of_a_style_only_an_editor_sent_stays()
    {
        var session = await _api.OpenAsync();
        await session.CheckValuesAsync(Note, Json(new { text = "Body, still typing" }), Json(new { tone = "calm", shadow = "deep" }));
        Messages(session).ShouldBe([NoteWithDroppedStyles.NoStyle("bleed"), NoteWithDroppedStyles.NoStyle("shadow"), NoteWithDroppedStyles.NoStyle("span")]);

        _api.Style.Remove("bleed");
        (await session.ReloadPostAsync()).ShouldBeTrue(session.Error);

        Messages(session).ShouldBe([NoteWithDroppedStyles.NoStyle("shadow"), NoteWithDroppedStyles.NoStyle("span")]);
    }

    /// <summary>Without the field's list of styles the workspace names none as dropped, which is not a removal.</summary>
    [Fact]
    public async Task The_problems_stay_while_Content_holds_the_styles_even_when_they_are_not_named()
    {
        var session = await _api.OpenAsync();
        await session.CheckValuesAsync(Note, Json(new { text = "Body" }), now: true);

        _api.ListsStyles = false;
        (await session.ReloadPostAsync()).ShouldBeTrue(session.Error);

        Keys(session).ShouldBeEmpty();
        Messages(session).ShouldBe([NoteWithDroppedStyles.NoStyle("bleed"), NoteWithDroppedStyles.NoStyle("span")]);
    }
}

/// <summary>A values save through DynamicFields' editor inline in Properties: the other of the two editors.</summary>
public sealed class DroppedStyleInlineEditorTests : BunitContext
{
    private const string Note = NoteWithDroppedStyles.Note;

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
    private readonly NoteWithDroppedStyles _api = new();

    public DroppedStyleInlineEditorTests()
    {
        Services.AddSingleton<IStudioPanels>(new Panels());
        Services.AddSingleton<IPageContext>(_context);
        Services.AddSingleton<IModuleDialogs>(new EditorDialogs());
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public async Task After_an_Apply_the_styles_and_their_problems_are_still_there()
    {
        var session = await _api.OpenAsync();
        var cut = Render<ValueEditorHost>(p => p.Add(h => h.Session, session).Add(h => h.ContentId, Note));
        string token = "";
        cut.WaitForAssertion(() =>
        {
            using var request = JsonDocument.Parse(_context.Get(NodeEditorKeys.Request).ShouldNotBeNull());
            token = request.RootElement.GetProperty("token").GetString()!;
        });

        await cut.InvokeAsync(() => _context.Set(NodeEditorKeys.Apply, JsonSerializer.Serialize(new
        {
            token, n = 1, field = "block.note", version = 2, nodeId = NoteWithDroppedStyles.Node,
            content = new { text = "From Properties" }, style = new { tone = "loud" }
        })));

        // The host clears the answer once the save is over.
        cut.WaitForAssertion(() => _context.Get(NodeEditorKeys.Apply).ShouldBeNull());
        var sent = _api.Saves.ShouldHaveSingleItem();
        sent.GetProperty("values").GetProperty("text").GetString().ShouldBe("From Properties");
        JsonElement.DeepEquals(sent.GetProperty("style"), JsonSerializer.SerializeToElement(new { tone = "loud" })).ShouldBeTrue(sent.GetRawText());
        session.DroppedStylesOf(Note).Select(d => d.Key).ShouldBe(["bleed", "span"]);
        session.Problems.Select(p => session.DroppedStyleOf(p)?.Key).Order(StringComparer.Ordinal).ShouldBe(["bleed", "span"]);
    }
}

/// <summary>What the editor sees of it: the styles in Properties, the button on the Problems row, and the confirmation.</summary>
public sealed class DroppedStyleUiTests : BunitContext
{
    private const string Note = NoteWithDroppedStyles.Note;

    private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;
    private readonly NoteWithDroppedStyles _api = new();

    public DroppedStyleUiTests()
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
        [.. cut.FindAll("[data-cd='dropped-style']").Select(e => e.GetAttribute("data-key"))];

    private static void Ask(IRenderedComponent<DroppedValuesSection> cut, string key) =>
        cut.Find($"[data-cd='dropped-style'][data-key='{key}'] [data-cd='remove-style']").Click();

    [Fact]
    public async Task Properties_names_each_style_and_what_it_is_set_to()
    {
        var cut = Section(await _api.OpenAsync());

        Listed(cut).ShouldBe(["bleed", "span"]);
        cut.Find("[data-cd='dropped-style'][data-key='bleed'] .cd-dropped__holds").TextContent.ShouldBe("full");
        cut.Find("[data-cd='dropped-style'][data-key='span'] .cd-dropped__holds").TextContent.ShouldBe("base: full, md: half");
        cut.Markup.ShouldContain("Styles the field no longer has");
        cut.Markup.ShouldContain("Saving the values keeps the style.");
        cut.Markup.ShouldNotContain("Values the field no longer has");
    }

    [Fact]
    public async Task A_value_and_a_style_of_one_name_each_show_under_their_own_heading()
    {
        _api.HoldsValues("""{"text":"Body","bleed":"a value"}""");

        var cut = Section(await _api.OpenAsync());

        cut.Find("[data-cd='dropped-value'][data-key='bleed'] .cd-dropped__holds").TextContent.ShouldBe("a value");
        cut.Find("[data-cd='dropped-style'][data-key='bleed'] .cd-dropped__holds").TextContent.ShouldBe("full");
    }

    [Fact]
    public async Task A_content_that_holds_only_its_fields_styles_shows_nothing()
    {
        _api.Holds("""{"tone":"calm"}""");

        Section(await _api.OpenAsync()).Markup.Trim().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("""{"bleed":null}""")]
    [InlineData("""{"bleed":""}""")]
    [InlineData("""{"bleed":{}}""")]
    public async Task A_style_set_to_nothing_says_so(string style)
    {
        _api.Holds(style);

        var cut = Section(await _api.OpenAsync());

        cut.Find("[data-cd='dropped-style'][data-key='bleed'] .cd-dropped__holds").TextContent.ShouldBe("(not set)");
    }

    [Fact]
    public async Task Remove_asks_first_with_what_the_style_is_set_to()
    {
        var cut = Section(await _api.OpenAsync());

        Ask(cut, "span");

        var ask = cut.Find("[data-cd='remove-style-ask']").TextContent;
        ask.ShouldContain("Remove the style “span”?");
        ask.ShouldContain("It is set to");
        ask.ShouldContain("base: full, md: half");
        ask.ShouldContain("The style is taken out of the content, in every post that uses the content.");
        ask.ShouldContain("A published page keeps the style until its post is published again.");
        _api.Removals.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("accepted", true)]
    [InlineData("draft", false)]
    public async Task An_accepted_content_is_said_to_go_back_to_the_desk(string stage, bool said)
    {
        _api.Stage = stage;
        var cut = Section(await _api.OpenAsync());

        Ask(cut, "bleed");

        cut.Find("[data-cd='remove-style-ask']").TextContent.Contains("The content goes back to the Desk: it has to be accepted again.").ShouldBe(said);
    }

    [Fact]
    public async Task Cancel_removes_nothing()
    {
        var cut = Section(await _api.OpenAsync());
        Ask(cut, "bleed");

        cut.Find("[data-cd='remove-style-cancel']").Click();

        cut.FindAll("[data-cd='remove-style-ask']").ShouldBeEmpty();
        _api.Removals.ShouldBeEmpty();
    }

    [Fact]
    public async Task Confirming_takes_that_style_out()
    {
        var session = await _api.OpenAsync();
        var cut = Section(session);
        Ask(cut, "bleed");

        cut.Find("[data-cd='remove-style-confirm']").Click();

        cut.WaitForAssertion(() => _api.Removals.ShouldHaveSingleItem().GetProperty("key").GetString().ShouldBe("bleed"));
        cut.WaitForAssertion(() => session.DroppedStylesOf(Note).Select(d => d.Key).ShouldBe(["span"]));
        cut.Render(p => p.Add(s => s.ContentId, Note));
        Listed(cut).ShouldBe(["span"]);
    }

    [Fact]
    public async Task The_revision_sent_is_the_one_the_question_was_asked_about()
    {
        var session = await _api.OpenAsync();
        var cut = Section(session);
        Ask(cut, "bleed");
        _api.Revision = 4;
        await cut.InvokeAsync(() => session.ReloadPostAsync());

        cut.Find("[data-cd='remove-style-confirm']").Click();

        cut.WaitForAssertion(() => _api.Removals.ShouldHaveSingleItem().GetProperty("revision").GetInt32().ShouldBe(3));
    }

    [Fact]
    public async Task While_the_values_may_not_be_changed_the_button_is_disabled_and_says_why()
    {
        _api.Lock = new { holderId = "w2", holderName = "Sara", expiresAt = DateTimeOffset.UtcNow.AddMinutes(30), mine = false };
        var cut = Section(await _api.OpenAsync());

        var row = cut.Find("[data-cd='dropped-style'][data-key='bleed']");
        row.QuerySelector("[data-cd='remove-style']")!.HasAttribute("disabled").ShouldBeTrue();
        row.QuerySelector("[data-cd='remove-style-why']")!.TextContent.ShouldContain("Sara");
    }

    [Fact]
    public async Task The_texts_are_in_Arabic_too()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("ar");
        string[] texts =
        [
            "Styles the field no longer has",
            "Content does not send this content for review, or publish its post, while it holds a style its field no longer has. Saving the values keeps the style.",
            "Remove the style…", "Remove the style “{0}”?", "Remove the style", "It is set to", "(not set)",
            "The style is taken out of the content, in every post that uses the content.",
            "The content goes back to the Desk: it has to be accepted again.",
            "A published page keeps the style until its post is published again. Content keeps it in the content's earlier revisions.",
            "Apply or cancel your changes to this content's values first.",
            "This style is not there any more.",
            "Someone changed this content in Content meanwhile; it is reloaded. Look at the style again.",
            "Content refused to remove the style: see Problems.",
            "The style is removed."
        ];
        texts.Where(t => ModuleTexts.L[t].ResourceNotFound).ShouldBeEmpty();

        var cut = Section(await _api.OpenAsync());
        cut.Markup.ShouldContain("خيارات تنسيق لم تعد في الحقل");
    }

    [Fact]
    public async Task Problems_offers_it_on_the_rows_about_such_styles_and_the_click_does_not_select_the_content()
    {
        var session = await _api.OpenAsync();
        (await session.CheckAsync()).ShouldBeTrue(session.Error);
        StudioSessions.Add(session);
        try
        {
            var cut = Render<ProblemsPanel>(p => p.Add(t => t.Context,
                new ContributionContext("contentdesigner.pane", StudioKeys.Post, NoteWithDroppedStyles.Post.ToString(CultureInfo.InvariantCulture))));
            cut.FindAll(".cd-problem").Count.ShouldBe(3);
            var about = cut.FindAll(".cd-problem").Single(row => row.TextContent.Contains("About a style the field has."));
            about.QuerySelectorAll("[data-cd='remove-style']").ShouldBeEmpty();
            cut.FindAll("[data-cd='remove-style']").Count.ShouldBe(2);
            cut.FindAll("[data-cd='remove-value']").ShouldBeEmpty();

            cut.FindAll(".cd-problem").Single(row => row.TextContent.Contains(NoteWithDroppedStyles.NoStyle("bleed")))
                .QuerySelector("[data-cd='remove-style']")!.Click();

            session.Selected.ShouldBeNull();
            cut.Find("[data-cd='remove-style-ask']").TextContent.ShouldContain("Remove the style “bleed”?");
        }
        finally { StudioSessions.Remove(session); }
    }
}
