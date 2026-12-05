using System.Net;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// E4: a content's values are checked while they are typed and before they are saved; Problems and the canvas marks
/// show that check in place of the last Check's findings of the node.
/// </summary>
public class ChecksWhileTypingTests
{
    private const string Heading = "11111111-1111-1111-1111-111111111111";
    private const string Part = "content:" + Heading;
    private const string TooShort = "Heading: at least 3 characters.";
    private const string Stale = "Heading: from the last Check.";

    /// <summary>
    /// The module's API with one heading content. Its check finds a heading under 3 characters; the whole Check always
    /// reports <see cref="Stale"/> for the node and one design finding.
    /// </summary>
    private sealed class Api : HttpMessageHandler
    {
        public string Text { get; set; } = "Hello";
        public HttpStatusCode CheckAnswer { get; set; } = HttpStatusCode.OK;
        public HttpStatusCode SaveAnswer { get; set; } = HttpStatusCode.OK;
        public List<JsonElement> Checks { get; } = [];
        public List<string> Calls { get; } = [];

        private object Workspace() => new
        {
            post = new { id = 7, publicId = "pub-7", title = "A post", kind = "post.news", kindVersion = 1, version = 1 },
            contents = new[] { new { contentId = Heading, nodeId = "n-1", fieldKey = "block.heading", fieldVersion = 1, stage = "draft" } },
            document = new
            {
                kind = "post.news", title = "A post", culture = "en", direction = "ltr", root = new { headline = "A post" },
                contents = new[] { new { id = Heading, nodeId = "n-1", fieldKey = "block.heading", fieldVersion = 1, content = new { text = Text }, style = new { size = "lg" } } }
            },
            kindValues = Array.Empty<object>(),
            blockFields = new Dictionary<string, object[]> { ["block.heading"] = [new { key = "text", label = "Heading", kind = "Text", required = true }] },
            fieldStyles = new { },
            design = new
            {
                postId = 7, publicId = "pub-7", kind = "post.news", version = 1,
                draft = StudioJson.ToApi(new DViews(new DView([new DRegion("body", "Section")], [new DPlacement(Part, "body", 0)]),
                    DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile)))
            },
            rights = new { postId = 7, canArrange = true, canPublish = true }
        };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            async Task<JsonElement> Body() => JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement.Clone();
            if (path.EndsWith("/check-node", StringComparison.Ordinal))
            {
                var sent = await Body();
                Checks.Add(sent);
                Calls.Add("check");
                if (CheckAnswer != HttpStatusCode.OK) return Json(new { status = (int)CheckAnswer, detail = "No." }, CheckAnswer);
                var text = sent.GetProperty("content").TryGetProperty("text", out var t) ? t.GetString()! : "";
                return Json(new
                {
                    problems = text.Length >= 3
                        ? Array.Empty<object>()
                        : [new { severity = "Error", code = "content", path = "/content/text", message = TooShort, nodeId = "n-1" }]
                });
            }
            if (path.EndsWith("/design/check", StringComparison.Ordinal))
                return Json(new
                {
                    valid = false, errors = 2, warnings = 0, ampCssLimit = 75000,
                    problems = new object[]
                    {
                        new { severity = "Error", code = "content", path = "/children/0/content/text", message = Stale, nodeId = "n-1" },
                        new { severity = "Error", code = "unplaced", path = "/mobile", message = "Design finding." }
                    }
                });
            if (path.EndsWith("/text", StringComparison.Ordinal) || path.EndsWith("/values", StringComparison.Ordinal))
            {
                var sent = await Body();
                Calls.Add("save");
                if (SaveAnswer != HttpStatusCode.OK) return Json(new { status = (int)SaveAnswer, detail = "Refused by Content." }, SaveAnswer);
                Text = sent.TryGetProperty("values", out var values) ? values.GetProperty("text").GetString()! : sent.GetProperty("text").GetString()!;
                return Json(Workspace());
            }
            if (path.EndsWith("/lock", StringComparison.Ordinal))
                return Json(new { applies = true, @lock = new { holderId = "me", expiresAt = DateTimeOffset.UtcNow.AddMinutes(30), mine = true } });
            if (path.EndsWith("/workspace", StringComparison.Ordinal)) return Json(Workspace());
            if (path.EndsWith("/rights", StringComparison.Ordinal)) return Json(new { postId = 7, canArrange = true, canPublish = true });
            if (path.EndsWith("/events", StringComparison.Ordinal)) return Json(new { events = Array.Empty<object>(), last = 0, more = false });
            return Json(Array.Empty<object>());
        }

        private static HttpResponseMessage Json(object value, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = new StringContent(JsonSerializer.Serialize(value, StudioJson.Options), System.Text.Encoding.UTF8, "application/json") };
    }

    private sealed class NoDrafts : IDraftStore
    {
        public Task<bool> SaveAsync(string key, StoredDraft draft) => Task.FromResult(true);
        public Task<StoredDraft?> LoadAsync(string key) => Task.FromResult<StoredDraft?>(null);
        public Task RemoveAsync(string key) => Task.CompletedTask;
    }

    private static async Task<StudioSession> Opened(Api api)
    {
        var client = new ContentDesignerClient(new HttpClient(api) { BaseAddress = new Uri("http://localhost/") });
        var session = new StudioSession(7, () => client, e => e.Message, (_, _) => ValueTask.CompletedTask, new NoDrafts(), "editor-1")
        {
            CheckDelay = TimeSpan.Zero
        };
        (await session.OpenAsync()).ShouldBeTrue(session.Error);
        return session;
    }

    private static JsonElement Values(string text) => JsonSerializer.SerializeToElement(new { text });

    private static string[] Messages(StudioSession session) => [.. session.Problems.Select(p => p.Message).Order(StringComparer.Ordinal)];

    private static bool Marked(StudioSession session) =>
        ProblemTargets.Marks(session.Problems, Views.Mobile, session.Views, session.Document).ContainsKey(Part);

    [Fact]
    public async Task Typed_values_show_in_problems_and_mark_the_content_without_a_Check()
    {
        var api = new Api();
        var session = await Opened(api);
        var changes = 0;
        session.Changed += () => changes++;

        await session.CheckValuesAsync(Heading, Values("Hi"));

        var sent = api.Checks.ShouldHaveSingleItem();
        sent.GetProperty("field").GetString().ShouldBe("block.heading");
        sent.GetProperty("fieldVersion").GetInt32().ShouldBe(1);
        sent.GetProperty("nodeId").GetString().ShouldBe("n-1");
        sent.GetProperty("style").GetProperty("size").GetString().ShouldBe("lg");
        var problem = session.Problems.ShouldHaveSingleItem();
        problem.Message.ShouldBe(TooShort);
        session.IsUnsaved(problem).ShouldBeTrue();
        Marked(session).ShouldBeTrue();
        changes.ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task The_nodes_check_replaces_its_content_findings_of_the_last_Check_and_no_others()
    {
        var session = await Opened(new Api());
        await session.CheckAsync();

        await session.CheckValuesAsync(Heading, Values("Hi"));
        Messages(session).ShouldBe(["Design finding.", TooShort]);

        await session.CheckValuesAsync(Heading, Values("Higher")); // fixed while typing: gone at once
        Messages(session).ShouldBe(["Design finding."]);
        Marked(session).ShouldBeFalse();
    }

    [Fact]
    public async Task Going_back_to_the_saved_values_drops_the_check()
    {
        var api = new Api();
        var session = await Opened(api);
        await session.CheckAsync();
        await session.CheckValuesAsync(Heading, Values("Hi"));

        await session.CheckValuesAsync(Heading, Values("Hello"));

        api.Checks.Count.ShouldBe(1);
        Messages(session).ShouldBe(["Design finding.", Stale]);
    }

    [Fact]
    public async Task A_cancelled_edit_takes_its_findings_with_it()
    {
        var session = await Opened(new Api());
        await session.CheckValuesAsync(Heading, Values("Hi"));

        session.DropDraftCheck(Heading);

        session.Problems.ShouldBeEmpty();
    }

    [Fact]
    public async Task Typing_on_checks_only_what_the_values_rest_at()
    {
        var api = new Api();
        var session = await Opened(api);
        session.CheckDelay = TimeSpan.FromMilliseconds(50);

        var first = session.CheckValuesAsync(Heading, Values("H"));
        var second = session.CheckValuesAsync(Heading, Values("Hi"));
        await Task.WhenAll(first, second);

        api.Checks.ShouldHaveSingleItem().GetProperty("content").GetProperty("text").GetString().ShouldBe("Hi");
    }

    [Fact]
    public async Task A_whole_Check_keeps_what_is_still_unsaved()
    {
        var session = await Opened(new Api());
        await session.CheckValuesAsync(Heading, Values("Hi"));

        await session.CheckAsync();

        Messages(session).ShouldBe(["Design finding.", TooShort]);
    }

    [Fact]
    public async Task Values_are_checked_before_they_are_saved_and_the_next_Check_speaks_for_them()
    {
        var api = new Api();
        var session = await Opened(api);

        (await session.EditContentValuesAsync(Heading, Values("Hi"), Values("Hello"))).ShouldBeTrue(session.Error);

        api.Calls.ShouldBe(["check", "save"]);
        var problem = session.Problems.ShouldHaveSingleItem();
        problem.Message.ShouldBe(TooShort);
        session.IsUnsaved(problem).ShouldBeFalse(); // Content took them
        await session.CheckAsync();
        Messages(session).ShouldBe(["Design finding.", Stale]);
    }

    [Fact]
    public async Task Values_checked_while_typed_are_not_checked_again_on_save()
    {
        var api = new Api();
        var session = await Opened(api);
        await session.CheckValuesAsync(Heading, Values("Welcome"));

        await session.EditContentValuesAsync(Heading, Values("Welcome"), Values("Hello"));

        api.Calls.ShouldBe(["check", "save"]);
    }

    [Fact]
    public async Task A_text_edited_in_place_is_checked_before_it_is_saved()
    {
        var api = new Api();
        var session = await Opened(api);
        await session.CheckAsync();

        (await session.EditTextAsync(Part, "Welcome")).ShouldBeTrue(session.Error);

        api.Calls.ShouldBe(["check", "save"]);
        api.Checks.ShouldHaveSingleItem().GetProperty("content").GetProperty("text").GetString().ShouldBe("Welcome");
        Messages(session).ShouldBe(["Design finding."]); // the Check's finding of the old text is gone
    }

    [Fact]
    public async Task A_text_Content_refuses_leaves_no_finding_of_a_text_not_shown()
    {
        var api = new Api { SaveAnswer = HttpStatusCode.Forbidden };
        var session = await Opened(api);

        (await session.EditTextAsync(Part, "Hi")).ShouldBeFalse();

        session.Problems.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task A_check_that_cannot_be_made_is_silent_and_never_stops_the_save(HttpStatusCode answer)
    {
        var api = new Api { CheckAnswer = answer };
        var session = await Opened(api);

        (await session.EditContentValuesAsync(Heading, Values("Hi"), Values("Hello"))).ShouldBeTrue(session.Error);

        session.Error.ShouldBeNull();
        session.Problems.ShouldBeEmpty();
        api.Calls.ShouldBe(["check", "save"]);
    }

    [Fact]
    public async Task A_refused_check_is_not_asked_again()
    {
        var api = new Api { CheckAnswer = HttpStatusCode.Forbidden };
        var session = await Opened(api);

        await session.CheckValuesAsync(Heading, Values("Hi"));
        await session.CheckValuesAsync(Heading, Values("Ho"));

        api.Checks.Count.ShouldBe(1);
    }

    [Fact]
    public void The_panels_draft_reads_from_the_page_context()
    {
        var draft = ValueEditorDraft.Parse("""{"token":"t","content":{"text":"Hi"},"style":{}}""");

        draft!.Token.ShouldBe("t");
        draft.Content.GetProperty("text").GetString().ShouldBe("Hi");
        ValueEditorDraft.Parse(null).ShouldBeNull();
        ValueEditorDraft.Parse("not json").ShouldBeNull();
    }
}
