using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using soft.square.net.ContentDesigner.Rendering;
using System.Net;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// A content's values edited with DynamicFields' editor (E2 from the canvas, E3 in Properties): what a double-click or
/// Enter / F2 does, the editor's request (read only with the reason, Content's refusals, the token), and saving what
/// the dialog answers through Content with the rights of text edited in place.
/// </summary>
public partial class ValueEditingTests
{
    private const string Heading = "11111111-1111-1111-1111-111111111111";
    private const string Image = "22222222-2222-2222-2222-222222222222";
    private const string HeadingPart = "content:" + Heading;
    private const string ImagePart = "content:" + Image;
    private static readonly DateTimeOffset Start = new(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);

    private readonly List<string> _toasts = [];

    /// <summary>The module's API with a heading and an image content; the values edit and the lock answer as a test sets.</summary>
    internal sealed class Api : HttpMessageHandler
    {
        public string Caption { get; set; } = "Old caption";
        public object? ImageLock { get; set; }
        public bool CanArrange { get; set; } = true;
        public HttpStatusCode ValuesAnswer { get; set; } = HttpStatusCode.OK;
        public string ValuesDetail { get; set; } = "Refused by Content.";
        public List<JsonElement> ValueEdits { get; } = [];
        public List<JsonElement> TextEdits { get; } = [];
        public int LockCalls { get; private set; }

        /// <summary>The texts the fields' value rules keep from being typed, as the workspace names them.</summary>
        public object[]? RuleLocks { get; set; }

        /// <summary>The image content's file: an id, or MD3's placeholder.</summary>
        public object ImageFile { get; set; } = "asset-1";

        /// <summary>The contents sit in a body, as a <c>post.news</c> post holds them.</summary>
        public bool InBody { get; set; }

        /// <summary>P28: the dialog the image's field names to edit its values (its <c>editorDialog</c>).</summary>
        public string? ImageDialog { get; set; }

        private object[] Held(params object[] blocks) => !InBody ? blocks :
            [new { id = "c-body", nodeId = "body", fieldKey = "block.body", fieldVersion = 1, content = new { }, style = new { }, children = blocks }];

        private object Workspace() => new
        {
            post = new { id = 7, publicId = "pub-7", title = "A post", kind = "post.news", kindVersion = 1, version = 1 },
            contents = new object[]
            {
                new { contentId = Heading, nodeId = "n-1", fieldKey = "block.heading", fieldVersion = 1, stage = "draft" },
                new { contentId = Image, nodeId = "n-2", fieldKey = "block.image", fieldVersion = 3, stage = "draft", @lock = ImageLock, editorDialog = ImageDialog }
            },
            document = new
            {
                kind = "post.news", title = "A post", culture = "ar", direction = "rtl",
                root = new { headline = "A post", datePublished = "2026-12-05" },
                values = new { headline = new { kind = "Text", label = "Headline" }, datePublished = new { kind = "Date", label = "Published" } },
                contents = Held(
                    new { id = Heading, nodeId = "n-1", fieldKey = "block.heading", fieldVersion = 1, content = new { text = "Hello" }, style = new { } },
                    new { id = Image, nodeId = "n-2", fieldKey = "block.image", fieldVersion = 3, content = new { image = ImageFile, caption = Caption }, style = new { size = "lg" } })
            },
            kindValues = Array.Empty<object>(),
            fieldStyles = new { },
            design = new
            {
                postId = 7, publicId = "pub-7", kind = "post.news", version = 1,
                draft = StudioJson.ToApi(new DViews(new DView([new DRegion("body", "Section")],
                    [new DPlacement("prop:headline", "body", 0), new DPlacement("prop:datePublished", "body", 1),
                     new DPlacement(HeadingPart, "body", 2), new DPlacement(ImagePart, "body", 3)]),
                    DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile)))
            },
            rights = new { postId = 7, canArrange = CanArrange, canPublish = CanArrange },
            ruleLocks = RuleLocks
        };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/values", StringComparison.Ordinal))
            {
                ValueEdits.Add(JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement.Clone());
                if (ValuesAnswer != HttpStatusCode.OK) return Json(new { status = (int)ValuesAnswer, detail = ValuesDetail }, ValuesAnswer);
                Caption = ValueEdits[^1].GetProperty("values").GetProperty("caption").GetString()!;
                return Json(Workspace());
            }
            if (path.EndsWith("/text", StringComparison.Ordinal))
            {
                TextEdits.Add(JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement.Clone());
                return Json(Workspace());
            }
            if (path.EndsWith("/lock", StringComparison.Ordinal))
            {
                LockCalls++;
                return Json(new { applies = true, @lock = new { holderId = "me", expiresAt = Start.AddMinutes(30), mine = true } });
            }
            if (path.EndsWith("/workspace", StringComparison.Ordinal)) return Json(Workspace());
            if (path.EndsWith("/rights", StringComparison.Ordinal)) return Json(new { postId = 7, canArrange = CanArrange, canPublish = CanArrange });
            if (path.EndsWith("/events", StringComparison.Ordinal)) return Json(new { events = Array.Empty<object>(), last = 0, more = false });
            return Json(Array.Empty<object>());
        }

        private static HttpResponseMessage Json(object value, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = new StringContent(JsonSerializer.Serialize(value, StudioJson.Options), System.Text.Encoding.UTF8, "application/json") };
    }

    /// <summary>DynamicFields' dialogs as the studio sees them: what was asked, and an answer a test sets.</summary>
    private sealed class Dialogs(bool available = true) : IModuleDialogs
    {
        public List<(string Id, JsonElement Parameters)> Shown { get; } = [];
        public Func<JsonElement, DialogResult> Answer { get; set; } = _ => DialogResult.Cancel();

        public Task<DialogResult> ShowAsync(string dialogId, object? parameters = null, DialogOptions? options = null, CancellationToken cancellationToken = default)
        {
            var json = DialogResult.ToJson(parameters) ?? default;
            Shown.Add((dialogId, json));
            return Task.FromResult(Answer(json));
        }

        public bool IsAvailable(string dialogId) => available && dialogId == NodeEditorKeys.Dialog;
    }

    private sealed class NoDrafts : IDraftStore
    {
        public Task<bool> SaveAsync(string key, StoredDraft draft) => Task.FromResult(true);
        public Task<StoredDraft?> LoadAsync(string key) => Task.FromResult<StoredDraft?>(null);
        public Task RemoveAsync(string key) => Task.CompletedTask;
    }

    internal async Task<StudioSession> Opened(Api api, Func<Exception, string>? describe = null)
    {
        var client = new ContentDesignerClient(new HttpClient(api) { BaseAddress = new Uri("http://localhost/") });
        var session = new StudioSession(7, () => client, describe ?? (e => e.Message), (text, _) => { _toasts.Add(text); return ValueTask.CompletedTask; },
            new NoDrafts(), "editor-1") { Now = () => Start };
        (await session.OpenAsync()).ShouldBeTrue(session.Error);
        return session;
    }

    private static DialogResult Saved(string caption) =>
        DialogResult.Ok(new { field = "block.image", version = 3, nodeId = "n-2", content = new { image = "asset-2", caption }, style = new { size = "sm" } });

    // ───────────── MD3: withdrawn files ─────────────

    private static object Gone => new { withdrawn = new { reason = "legal", at = "2026-12-05T00:00:00Z" }, itemId = "x", width = 1200, height = 675 };

    [Fact]
    public async Task A_withdrawn_image_is_listed_and_its_Replace_opens_the_editor_on_it()
    {
        var session = await Opened(new Api { ImageFile = Gone });

        var gone = session.WithdrawnValues().ShouldHaveSingleItem();
        gone.ContentId.ShouldBe(Image);
        gone.Key.ShouldBe("image");

        var dialogs = new Dialogs();
        await session.OpenValueEditorAsync(dialogs, gone.ContentId!, gone.Key);
        var (id, parameters) = dialogs.Shown.ShouldHaveSingleItem();
        id.ShouldBe(NodeEditorKeys.Dialog);
        parameters.GetProperty("focus").GetString().ShouldBe("image");
    }

    [Fact]
    public async Task A_post_without_withdrawn_files_lists_none() => (await Opened(new Api())).WithdrawnValues().ShouldBeEmpty();

    [Theory]
    [InlineData("en", false, "Image withdrawn", "ltr")]
    [InlineData("ar", false, "صورة محجوبة", "rtl")]
    [InlineData("en", true, "Image withdrawn", "ltr")]
    [InlineData("ar", true, "صورة محجوبة", "rtl")]
    public async Task Every_view_shows_the_box_without_a_link_or_a_file(string culture, bool amp, string label, string dir)
    {
        var session = await Opened(new Api { ImageFile = Gone });
        var renderer = new PageRenderer(new ServiceCollection().BuildServiceProvider(), NullLoggerFactory.Instance);
        var document = session.Document! with { Culture = culture, CanonicalUrl = "https://example.com/post" };
        foreach (var view in amp ? [Views.Amp] : Views.Web)
        {
            var design = RenderMapping.Design(session.Views!, session.BlockTemplates);
            // AMP: the published AMP page's model; the web views: the canvas's.
            var page = amp ? ResponsiveMerge.Amp(document, design) : RenderMapping.Page(document, design, view, _ => false);
            var html = System.Net.WebUtility.HtmlDecode(await renderer.RenderBodyAsync(page, RenderMapping.Settings(null)));

            html.ShouldContain($"aria-label=\"{label}\"");
            html.ShouldContain($"dir=\"{dir}\"");
            html.ShouldContain(amp ? "<amp-layout layout=\"responsive\" width=\"1200\" height=\"675\"" : "aspect-ratio:1200/675");
            html.ShouldNotContain("<img");
            html.ShouldNotContain("<amp-img");
            html.ShouldNotContain("<a ");
            if (!amp) html.ShouldContain("background:#e5e7eb;color:#374151");
            else
            {
                // The project's own AMP rules, on the whole page; the box's colours are in its custom CSS.
                var published = await renderer.AmpAsync(document, design, RenderMapping.Settings(null));
                published.AmpIssues.ShouldBeEmpty();
                published.Html.ShouldContain("background:#e5e7eb;color:#374151");
            }
        }
    }

    [Fact]
    public void The_boxes_text_contrasts_with_its_background()
    {
        static double Luminance(string hex)
        {
            double Channel(int at)
            {
                var c = Convert.ToInt32(hex.Substring(at, 2), 16) / 255.0;
                return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Channel(1) + 0.7152 * Channel(3) + 0.0722 * Channel(5);
        }
        // WCAG AAA: gray-700 on gray-200, the colors the test above finds in the page.
        ((Luminance("#e5e7eb") + 0.05) / (Luminance("#374151") + 0.05)).ShouldBeGreaterThanOrEqualTo(7);
    }

    // ───────────── contents inside a body ─────────────

    [Fact]
    public async Task A_content_inside_a_body_is_edited_with_its_values()
    {
        var api = new Api { InBody = true };
        var session = await Opened(api);

        var request = ValueEditing.For(session, Image)!;
        request.Content!.Value.GetProperty("caption").GetString().ShouldBe("Old caption");
        StudioThumbs.Content(session.Document, Image).ShouldNotBeNull();
        StudioText.Content(session, Image).ShouldBe("Image: Old caption");

        (await session.OpenValueEditorAsync(new Dialogs { Answer = _ => Saved("New caption") }, Image)).ShouldBeTrue();

        api.ValueEdits.ShouldHaveSingleItem().GetProperty("before").GetProperty("caption").GetString().ShouldBe("Old caption");
    }

    [Fact]
    public async Task A_withdrawn_image_inside_a_body_names_its_content()
    {
        var session = await Opened(new Api { InBody = true, ImageFile = Gone });

        session.WithdrawnValues().ShouldHaveSingleItem().ContentId.ShouldBe(Image);
    }

    // ───────────── what activating a part does ─────────────

    [Fact]
    public async Task Text_is_edited_in_place_other_values_open_the_editor_and_post_values_say_where()
    {
        var session = await Opened(new Api());

        ValueEditing.Activate(session, HeadingPart).ShouldBe(ActivateKind.Text);
        ValueEditing.Activate(session, ImagePart).ShouldBe(ActivateKind.Values);
        ValueEditing.Activate(session, "prop:datePublished").ShouldBe(ActivateKind.PostValue);
        ValueEditing.Activate(session, "prop:headline").ShouldBe(ActivateKind.Text);
        ValueEditing.Activate(session, "region:body").ShouldBe(ActivateKind.None);
        ValueEditing.Activate(session, null).ShouldBe(ActivateKind.None);
    }

    [Fact]
    public async Task A_text_that_may_not_be_edited_in_place_opens_its_values_read_only()
    {
        var session = await Opened(new Api { CanArrange = false });

        ValueEditing.Activate(session, HeadingPart).ShouldBe(ActivateKind.Values);
        ValueEditing.For(session, Heading)!.ReadOnly.ShouldBeTrue();
    }

    [Fact]
    public async Task A_post_value_that_is_not_text_is_left_to_Content()
    {
        var session = await Opened(new Api());
        var dialogs = new Dialogs();

        (await session.ActivateAsync(dialogs, "prop:datePublished")).ShouldBe(ActivateKind.PostValue);

        dialogs.Shown.ShouldBeEmpty();
        _toasts.ShouldHaveSingleItem().ShouldBe("This value of the post is edited in Content.");
    }

    // ───────────── the editor's request ─────────────

    [Fact]
    public async Task The_request_carries_the_content_and_a_token_that_follows_its_values()
    {
        var api = new Api();
        var session = await Opened(api);

        var request = ValueEditing.For(session, Image, focus: "caption")!;
        request.Field.ShouldBe("block.image");
        request.Version.ShouldBe(3);
        request.NodeId.ShouldBe("n-2");
        request.PostId.ShouldBe("7");
        request.Focus.ShouldBe("caption");
        request.ReadOnly.ShouldBeFalse();
        request.Content!.Value.GetProperty("caption").GetString().ShouldBe("Old caption");
        request.Style!.Value.GetProperty("size").GetString().ShouldBe("lg");
        ValueEditing.For(session, Image)!.Token.ShouldBe(request.Token); // the same values, the same token
        ValueEditing.For(session, Heading)!.Token.ShouldNotBe(request.Token);

        api.Caption = "Changed by someone";
        await session.ReloadPostAsync();
        ValueEditing.For(session, Image)!.Token.ShouldNotBe(request.Token);

        var json = JsonDocument.Parse(request.ToJson()).RootElement;
        json.GetProperty("token").GetString().ShouldBe(request.Token);
        json.GetProperty("readOnly").GetBoolean().ShouldBeFalse();
        ValueEditing.For(session, "no-such-content").ShouldBeNull();
    }

    [Fact]
    public async Task Anothers_lock_makes_the_request_read_only_with_who_holds_it()
    {
        var session = await Opened(new Api { ImageLock = new { holderId = "w2", holderName = "Sara", expiresAt = Start.AddMinutes(30), mine = false } });

        var request = ValueEditing.For(session, Image)!;

        request.ReadOnly.ShouldBeTrue();
        request.Reason!.ShouldContain("Sara");
        session.CanEditValues(Image).ShouldBeFalse();
        session.CanEditValues(Heading).ShouldBeTrue();
    }

    [Fact]
    public async Task A_read_only_post_makes_every_request_read_only()
    {
        var session = await Opened(new Api { CanArrange = false });

        var request = ValueEditing.For(session, Image)!;
        request.ReadOnly.ShouldBeTrue();
        request.Reason.ShouldBe("The post is read only now: you may not change it.");
        request.DialogParameters().ShouldNotBeNull();
        JsonSerializer.SerializeToElement(request.DialogParameters()).GetProperty("readOnly").GetBoolean().ShouldBeTrue();
    }

    // ───────────── E2: the dialog ─────────────

    [Fact]
    public async Task Double_clicking_a_picked_value_opens_the_editor_on_it_and_saves_its_answer_through_Content()
    {
        var api = new Api();
        var session = await Opened(api);
        var dialogs = new Dialogs { Answer = _ => Saved("New caption") };
        session.PickNode(ImagePart, "n-2-img", null, "image");

        (await session.ActivateAsync(dialogs, ImagePart)).ShouldBe(ActivateKind.Values);

        var (id, parameters) = dialogs.Shown.ShouldHaveSingleItem();
        id.ShouldBe("Module.DynamicFields/edit-content");
        parameters.GetProperty("field").GetString().ShouldBe("block.image");
        parameters.GetProperty("focus").GetString().ShouldBe("image");
        parameters.GetProperty("nodeId").GetString().ShouldBe("n-2");
        parameters.GetProperty("culture").GetString().ShouldBe("ar");
        parameters.TryGetProperty("readOnly", out var ro).ShouldBeTrue();
        ro.ValueKind.ShouldBe(JsonValueKind.Null);
        api.LockCalls.ShouldBe(1); // the lock is taken before the editor opens

        var edit = api.ValueEdits.ShouldHaveSingleItem();
        edit.GetProperty("values").GetProperty("image").GetString().ShouldBe("asset-2");
        edit.GetProperty("before").GetProperty("caption").GetString().ShouldBe("Old caption");
        edit.GetProperty("style").GetProperty("size").GetString().ShouldBe("sm");
        ValueEditing.ValuesOf(session.Document, Image)!.Value.GetProperty("caption").GetString().ShouldBe("New caption");
    }

    [Fact]
    public async Task A_canceled_editor_saves_nothing()
    {
        var api = new Api();
        var session = await Opened(api);

        (await session.OpenValueEditorAsync(new Dialogs(), Image)).ShouldBeFalse();

        api.ValueEdits.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_read_only_editor_never_saves_and_takes_no_lock()
    {
        var api = new Api { CanArrange = false };
        var session = await Opened(api);
        var dialogs = new Dialogs { Answer = _ => Saved("Sneaky") };

        (await session.OpenValueEditorAsync(dialogs, Image, "caption")).ShouldBeFalse();

        var parameters = dialogs.Shown.ShouldHaveSingleItem().Parameters;
        parameters.GetProperty("readOnly").GetBoolean().ShouldBeTrue();
        parameters.GetProperty("reason").GetString().ShouldBe("The post is read only now: you may not change it.");
        api.ValueEdits.ShouldBeEmpty();
        api.LockCalls.ShouldBe(0);
    }

    [Fact]
    public async Task Contents_refusal_makes_the_content_read_only_for_the_visit()
    {
        var api = new Api { ValuesAnswer = HttpStatusCode.Forbidden };
        var session = await Opened(api);
        var dialogs = new Dialogs { Answer = _ => Saved("Mine") };

        (await session.OpenValueEditorAsync(dialogs, Image)).ShouldBeFalse();

        session.CanEditValues(Image).ShouldBeFalse();
        session.ValuesReadOnlyReason(Image).ShouldBe("Content does not let you change this content.");
        ValueEditing.For(session, Image)!.ReadOnly.ShouldBeTrue();
    }

    [Fact]
    public async Task Without_DynamicFields_editor_the_studio_says_to_use_Properties()
    {
        var session = await Opened(new Api());
        var dialogs = new Dialogs(available: false);

        (await session.OpenValueEditorAsync(dialogs, Image)).ShouldBeFalse();

        dialogs.Shown.ShouldBeEmpty();
        _toasts.ShouldHaveSingleItem().ShouldContain("Properties");
    }

    // ───────────── E3: the inline editor's answer ─────────────

    [Fact]
    public void The_panels_answer_is_read_from_the_page_context()
    {
        var answer = ValueEditorAnswer.Parse("""{"token":"c:1","n":4,"field":"block.image","version":3,"nodeId":"n-2","content":{"caption":"x"},"style":{}}""")!;
        answer.Token.ShouldBe("c:1");
        answer.N.ShouldBe(4);
        answer.Content.GetProperty("caption").GetString().ShouldBe("x");
        ValueEditorAnswer.Parse(null).ShouldBeNull();
        ValueEditorAnswer.Parse("{oops").ShouldBeNull();
    }

    [Fact]
    public async Task Starting_to_change_values_takes_the_lock_only_when_the_caller_may()
    {
        var api = new Api();
        var session = await Opened(api);
        await session.StartValuesEditAsync(Image);
        api.LockCalls.ShouldBe(1);

        var locked = new Api { ImageLock = new { holderId = "w2", holderName = "Sara", expiresAt = Start.AddMinutes(30), mine = false } };
        var other = await Opened(locked);
        await other.StartValuesEditAsync(Image);
        locked.LockCalls.ShouldBe(0);
    }
}
