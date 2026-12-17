using System.Net;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// What the studio shows when a call is refused with 422. The answers are read through the generated client: for a status
/// the API declares it reads the problem details into the exception and keeps no text of the answer, for any other it
/// keeps the text.
/// </summary>
public sealed class RefusedByContentStudioTests
{
    private const string Text = "11111111-1111-1111-1111-111111111111";
    private const string FromLibrary = "22222222-2222-2222-2222-222222222222";
    private const string Part = "content:" + Text;

    private const string Problems =
        """{"status":422,"problems":[{"path":"/content/text","message":"Text is required.","nodeId":"n-1","code":"required"}]}""";

    private const string ProblemsAndDetail =
        """{"status":422,"detail":"Content refused it.","problems":[{"path":"/content/text","message":"Text is required.","nodeId":"n-1","code":"required"}]}""";

    /// <summary>The module's API with one text content. It refuses every change below with <see cref="Refusal"/>.</summary>
    private sealed class Api : HttpMessageHandler
    {
        private static readonly string[] Changes =
        [
            $"PUT /api/contentdesigner/posts/7/contents/{Text}/values",
            "PUT /api/contentdesigner/posts/7/text",
            "POST /api/contentdesigner/posts/7/contents",
            $"DELETE /api/contentdesigner/posts/7/contents/{Text}",
            "POST /api/contentdesigner/posts/7/design/publish" // the API declares no 422 for it
        ];

        public string Refusal { get; set; } = Problems;
        public List<string> Refused { get; } = [];

        private static object Rights() => new { postId = 7, canArrange = true, canPublish = true };

        private static object Workspace() => new
        {
            post = new { id = 7, publicId = "pub-7", title = "A post", kind = "post.news", kindVersion = 1, version = 1 },
            contents = new[] { new { contentId = Text, nodeId = "n-1", fieldKey = "block.text", fieldVersion = 1, stage = "draft" } },
            document = new
            {
                kind = "post.news", title = "A post", culture = "en", direction = "ltr", root = new { headline = "A post" },
                contents = new[] { new { id = Text, nodeId = "n-1", fieldKey = "block.text", fieldVersion = 1, content = new { text = "Hello" }, style = new { } } }
            },
            kindValues = Array.Empty<object>(),
            fieldStyles = new { },
            design = new
            {
                postId = 7, publicId = "pub-7", kind = "post.news", version = 1,
                draft = StudioJson.ToApi(new DViews(new DView([new DRegion("body", "Section")], [new DPlacement(Part, "body", 0)]),
                    DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile)))
            },
            rights = Rights()
        };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            var call = $"{request.Method} {path}";
            if (Changes.Contains(call))
            {
                Refused.Add(call);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.UnprocessableEntity)
                {
                    Content = new StringContent(Refusal, System.Text.Encoding.UTF8, "application/problem+json")
                });
            }
            if (path.EndsWith("/workspace", StringComparison.Ordinal)) return Json(Workspace());
            if (path.EndsWith("/rights", StringComparison.Ordinal)) return Json(Rights());
            if (path.EndsWith("/events", StringComparison.Ordinal)) return Json(new { events = Array.Empty<object>(), last = 0, more = false });
            if (path.EndsWith("/check-node", StringComparison.Ordinal)) return Json(new { problems = Array.Empty<object>() });
            return Json(Array.Empty<object>());
        }

        private static Task<HttpResponseMessage> Json(object value) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(value, StudioJson.Options), System.Text.Encoding.UTF8, "application/json")
        });
    }

    /// <summary>A failed call in words, as the studio page words it for its session.</summary>
    private sealed class Page : ContentDesignerPageBase
    {
        public static string Says(Exception e) => Describe(e);
    }

    private readonly Api _api = new();

    private async Task<StudioSession> Opened()
    {
        var client = new ContentDesignerClient(new HttpClient(_api) { BaseAddress = new Uri("http://localhost/") });
        var session = new StudioSession(7, () => client, Page.Says, (_, _) => ValueTask.CompletedTask);
        (await session.OpenAsync()).ShouldBeTrue(session.Error);
        session.Problems.ShouldBeEmpty();
        return session;
    }

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static Task<bool> SaveValues(StudioSession session) =>
        session.EditContentValuesAsync(Text, Json(new { text = "Mine" }), Json(new { text = "Hello" }));

    private static void Lists(StudioSession session) =>
        session.Problems.Where(p => p.Refused).Select(p => p.Message).ShouldBe(["Text is required."], session.Error);

    [Fact]
    public async Task A_refused_values_save_lists_Contents_reasons_in_Problems()
    {
        var session = await Opened();

        (await SaveValues(session)).ShouldBeFalse();

        _api.Refused.ShouldHaveSingleItem();
        Lists(session);
        session.Refusals.Of(Text).ShouldBe([new ContentRefusal(Text, "n-1", null, "/content/text", "Text is required.", "required")]);
        session.Error.ShouldBe("Content refused the values: see Problems.");
    }

    [Fact]
    public async Task A_refused_text_edited_in_place_lists_Contents_reasons_in_Problems()
    {
        var session = await Opened();

        (await session.EditTextAsync(Part, "Mine")).ShouldBeFalse();

        _api.Refused.ShouldHaveSingleItem();
        Lists(session);
        session.Refusals.Of(Text).ShouldBe([new ContentRefusal(Text, "n-1", null, "/content/text", "Text is required.", "required")]);
        session.Error.ShouldBe("Content refused the text: see Problems.");
        TextParts.TextOf(session.Document!, Part, "text").ShouldBe("Hello");
    }

    [Fact]
    public async Task A_refused_attach_lists_Contents_reasons_in_Problems()
    {
        var session = await Opened();
        _api.Refusal = ProblemsAndDetail;

        (await session.AttachAsync(FromLibrary, required: false)).ShouldBeFalse();

        _api.Refused.ShouldHaveSingleItem();
        Lists(session);
    }

    [Fact]
    public async Task A_refused_detach_lists_Contents_reasons_in_Problems()
    {
        var session = await Opened();
        _api.Refusal = ProblemsAndDetail;

        (await session.DetachAsync(Text)).ShouldBeFalse();

        _api.Refused.ShouldHaveSingleItem();
        Lists(session);
    }

    [Fact]
    public async Task A_refused_call_the_API_declares_no_422_for_lists_the_reasons_too()
    {
        var session = await Opened();
        _api.Refusal = ProblemsAndDetail;

        (await session.RunAsync(api => api.PublishDesignAsync(7, new PublishRequest { Version = 1 }))).ShouldBeFalse();

        _api.Refused.ShouldHaveSingleItem();
        Lists(session);
        session.Error.ShouldBe("422: Content refused it.");
    }

    [Theory]
    [InlineData("""{"status":422,"title":"Unprocessable Entity","detail":"The post holds 40 contents at most."}""", "422: The post holds 40 contents at most.")]
    [InlineData("""{"status":422,"title":"The field has no version 9."}""", "422: The field has no version 9.")]
    public async Task A_422_that_names_no_problems_says_what_the_answer_says(string answer, string said)
    {
        var session = await Opened();
        _api.Refusal = answer;

        (await SaveValues(session)).ShouldBeFalse();

        _api.Refused.ShouldHaveSingleItem();
        session.Error.ShouldBe(said);
        session.Problems.ShouldBeEmpty();
    }
}
