using System.Net;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;
using RenderDocument = soft.square.net.ContentDesigner.Rendering.Model.RenderDocument;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// The studio draws the post as readers get it (the workspace's rules-applied document: a hidden value is not drawn, a
/// calculated one is the computed one) and edits what Content holds, so a save never compares with a value nobody stored.
/// </summary>
public class ShownDocumentTests
{
    private const string Content1 = "11111111-1111-1111-1111-111111111111";
    private const string Part = "content:" + Content1;

    /// <summary>A free event: the price is hidden from readers, the total is the computed one. Stored: a price and a stale total.</summary>
    private sealed class Api : HttpMessageHandler
    {
        public string Heading { get; set; } = "Hello";
        public bool Rules { get; set; } = true;
        public HttpStatusCode EditAnswer { get; set; } = HttpStatusCode.OK;

        private object Document(object root) => new
        {
            kind = "post.news", title = "A post", culture = "en", direction = "ltr", root,
            contents = new[] { new { id = Content1, nodeId = "n-1", fieldKey = "block.heading", fieldVersion = 1, content = new { text = Heading }, style = new { } } }
        };

        private object Workspace() => new
        {
            post = new { id = 7, publicId = "pub-7", title = "A post", kind = "post.news", kindVersion = 1, version = 1 },
            contents = new[] { new { contentId = Content1, nodeId = "n-1", fieldKey = "block.heading", stage = "draft" } },
            document = Document(new { headline = "A post", price = 150, total = 1 }),
            shownDocument = Rules ? Document(new { headline = "A post", total = 6000 }) : null,
            kindValues = new[] { new { key = "headline", label = "Headline", kind = "Text", required = true } },
            blockFields = new Dictionary<string, object[]>
            {
                ["block.heading"] = [new { key = "text", label = "Heading", kind = "Text", required = true }]
            },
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
            if (path.EndsWith("/text", StringComparison.Ordinal))
            {
                var sent = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement;
                if (EditAnswer != HttpStatusCode.OK) return Json(new { status = (int)EditAnswer, detail = "Refused by Content." }, EditAnswer);
                Heading = sent.GetProperty("text").GetString()!;
                return Json(Workspace());
            }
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
        var session = new StudioSession(7, () => client, e => e.Message, (_, _) => ValueTask.CompletedTask, new NoDrafts(), "editor-1");
        (await session.OpenAsync()).ShouldBeTrue(session.Error);
        return session;
    }

    private static int? Number(RenderDocument document, string key) =>
        document.Root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : null;

    [Fact]
    public async Task The_canvas_gets_the_rules_applied_document_and_editing_the_stored_one()
    {
        var session = await Opened(new Api());

        Number(session.Shown!, "price").ShouldBeNull();
        Number(session.Shown!, "total").ShouldBe(6000);
        Number(session.Document!, "price").ShouldBe(150);
        Number(session.Document!, "total").ShouldBe(1);
    }

    [Fact]
    public async Task Without_a_rule_that_changes_anything_the_stored_document_is_drawn()
    {
        var session = await Opened(new Api { Rules = false });

        session.Shown.ShouldBeSameAs(session.Document);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "Good morning")]
    [InlineData(HttpStatusCode.Forbidden, "Hello")]
    public async Task A_text_typed_on_the_canvas_shows_at_once_and_keeps_the_rules_applied(HttpStatusCode answer, string after)
    {
        var session = await Opened(new Api { EditAnswer = answer });
        var whileSaving = new List<string>();
        session.Changed += () =>
        {
            if (session.SavingText.Count > 0)
                whileSaving.Add($"{TextParts.TextOf(session.Shown!, Part, "text")} {Number(session.Shown!, "price")} {Number(session.Shown!, "total")}");
        };

        (await session.EditTextAsync(Part, "Good morning")).ShouldBe(answer == HttpStatusCode.OK);

        whileSaving.ShouldNotBeEmpty();
        whileSaving[0].ShouldBe("Good morning  6000"); // shown at once, on the document the canvas draws
        TextParts.TextOf(session.Shown!, Part, "text").ShouldBe(after);
        Number(session.Shown!, "price").ShouldBeNull();
        Number(session.Shown!, "total").ShouldBe(6000);
    }
}
