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

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// The module's API with one note: its text, which the post shows as its translation in Arabic, and its style "tone",
/// which its field has, and "bleed", which its field no longer has. A values save is answered as the server answers it:
/// a conflict when the text, or a style the field has, is no longer what the request says the studio showed.
/// </summary>
internal sealed class NoteWithAStyle : HttpMessageHandler
{
    public const int Post = 7433; // not the post other tests' panels look up: the open sessions are shared
    public const string Note = "11111111-1111-1111-1111-111111111111";
    public const string Node = "n-1";

    public string Culture { get; set; } = "en";
    public string Original { get; private set; } = "Body";
    public string Arabic { get; private set; } = "النص";
    public Dictionary<string, string> Style { get; } = new() { ["tone"] = "calm", ["bleed"] = "full" };
    public int Revision { get; private set; } = 3;
    public List<JsonElement> Saves { get; } = [];

    /// <summary>A value Content holds that the note's field no longer has. Null for none.</summary>
    public string? Kicker { get; set; }

    /// <summary>Something to happen as a values save arrives.</summary>
    public Action Saving { get; set; } = () => { };

    /// <summary>The note's text as the post is read now.</summary>
    public string Text => Culture == "ar" ? Arabic : Original;

    private Dictionary<string, string> Values =>
        Kicker is null ? new() { ["text"] = Text } : new() { ["text"] = Text, ["kicker"] = Kicker };

    /// <summary>What the studio says, in its language, when nothing was saved because the content had changed.</summary>
    public string SomeoneChanged => Culture == "ar"
        ? "غيّر شخص ما هذا المحتوى في المحتوى في هذه الأثناء؛ أُعيد تحميله. عدّله مرة أخرى."
        : "Someone changed this content in Content meanwhile; it is reloaded. Edit it again.";

    public void SomebodySets(string style, string value)
    {
        Style[style] = value;
        Revision++;
    }

    public void SomebodyRemoves(string style)
    {
        Style.Remove(style).ShouldBeTrue();
        Revision++;
    }

    public void SomebodyRemovesTheKicker()
    {
        Kicker.ShouldNotBeNull();
        Kicker = null;
        Revision++;
    }

    public static void Same(JsonElement actual, object expected) =>
        JsonElement.DeepEquals(actual, JsonSerializer.SerializeToElement(expected)).ShouldBeTrue(actual.GetRawText());

    public async Task<StudioSession> OpenAsync()
    {
        var client = new ContentDesignerClient(new HttpClient(this) { BaseAddress = new Uri("http://localhost/") });
        var session = new StudioSession(Post, () => client, e => e.Message, (_, _) => ValueTask.CompletedTask, new NoDrafts(), "editor-1")
        {
            CheckDelay = TimeSpan.Zero
        };
        (await session.OpenAsync()).ShouldBeTrue(session.Error);
        session.Culture.ShouldBe(Culture);
        return session;
    }

    private sealed class NoDrafts : IDraftStore
    {
        public Task<bool> SaveAsync(string key, StoredDraft draft) => Task.FromResult(true);
        public Task<StoredDraft?> LoadAsync(string key) => Task.FromResult<StoredDraft?>(null);
        public Task RemoveAsync(string key) => Task.CompletedTask;
    }

    private object Workspace()
    {
        object[] dropped = [.. Style.Where(s => s.Key != "tone").Select(s => new { key = s.Key, value = s.Value })];
        object[] droppedValues = Kicker is null ? [] : [new { key = "kicker", value = Kicker }];
        var note = new Dictionary<string, object?>
        {
            ["id"] = Note, ["nodeId"] = Node, ["fieldKey"] = "block.note", ["fieldVersion"] = 2, ["content"] = Values,
            ["style"] = Style.Count > 0 ? Style : null // null: a content with no style
        };
        return new
        {
            post = new { id = Post, publicId = "pub", title = "A post", kind = "post.news", kindVersion = 1, version = 1 },
            contents = new[]
            {
                new
                {
                    contentId = Note, nodeId = Node, fieldKey = "block.note", fieldVersion = 2, stage = "draft", revision = Revision,
                    dropped = droppedValues.Length == 0 ? null : droppedValues,
                    droppedStyles = dropped.Length == 0 ? null : dropped
                }
            },
            document = new
            {
                kind = "post.news", title = "A post", culture = Culture, direction = Culture == "ar" ? "rtl" : "ltr", root = new { headline = "A post" },
                contents = new[] { note }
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

    private bool Conflicts(JsonElement sent)
    {
        if (sent.TryGetProperty("before", out var before) && before.ValueKind == JsonValueKind.Object
            && !JsonElement.DeepEquals(before, JsonSerializer.SerializeToElement(Values)))
            return true;
        if (!sent.TryGetProperty("style", out var style) || style.ValueKind != JsonValueKind.Object) return false;
        if (!sent.TryGetProperty("styleBefore", out var shown) || shown.ValueKind != JsonValueKind.Object) return false;
        return (shown.TryGetProperty("tone", out var tone) ? tone.GetString() : null) != Style.GetValueOrDefault("tone");
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var path = request.RequestUri!.AbsolutePath;
        async Task<JsonElement> Body() => JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement.Clone();
        if (path.EndsWith("/values", StringComparison.Ordinal))
        {
            var sent = await Body();
            Saves.Add(sent);
            Saving();
            if (Conflicts(sent)) return Json(new { status = 409, detail = "The content changed in Content." }, HttpStatusCode.Conflict);
            var text = sent.GetProperty("values").GetProperty("text").GetString()!;
            if (Culture == "ar") Arabic = text;
            else Original = text;
            // The field's style is taken as sent. The one it no longer has stays as it is held.
            if (sent.TryGetProperty("style", out var style) && style.ValueKind == JsonValueKind.Object)
            {
                Style.Remove("tone");
                if (style.TryGetProperty("tone", out var tone)) Style["tone"] = tone.GetString()!;
            }
            Revision++;
            return Json(Workspace());
        }
        if (path.EndsWith("/check-node", StringComparison.Ordinal))
        {
            // Every text but the saved one is found wrong, so a finding tells that values not saved are still checked.
            var typed = (await Body()).GetProperty("content").GetProperty("text").GetString();
            object[] problems = typed == Text ? [] : [new { severity = "Error", code = "content", path = "/content/text", message = "Not this text.", nodeId = Node }];
            return Json(new { problems });
        }
        if (path.EndsWith("/lock", StringComparison.Ordinal))
            return Json(new { applies = true, @lock = new { holderId = "me", expiresAt = DateTimeOffset.UtcNow.AddMinutes(30), mine = true } });
        if (path.EndsWith("/workspace", StringComparison.Ordinal)) return Json(Workspace());
        if (path.EndsWith("/rights", StringComparison.Ordinal)) return Json(new { postId = Post, canArrange = true, canPublish = true });
        if (path.EndsWith("/events", StringComparison.Ordinal)) return Json(new { events = Array.Empty<object>(), last = 0, more = false });
        return Json(Array.Empty<object>());
    }

    private static HttpResponseMessage Json(object value, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(JsonSerializer.Serialize(value, StudioJson.Options), System.Text.Encoding.UTF8, "application/json") };
}

/// <summary>
/// DynamicFields' editor inline in Properties, with a text typed and not applied while somebody else changes the content's
/// style. The editor's answer carries the styles the field has as it was given them, so an Apply that comes before the
/// studio has read the post again carries the style from before.
/// </summary>
public sealed class StyleChangedMeanwhileInlineEditorTests : BunitContext
{
    private const string Note = NoteWithAStyle.Note;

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

    /// <summary>
    /// DynamicFields' panel, as far as its contract with the host goes: on another token it shows the request's text and
    /// the style its field has, "tone", without what was typed, and clears its draft; while the token stays it keeps what
    /// is typed. Its answer carries the field's styles.
    /// </summary>
    private sealed class Editor
    {
        private readonly Context _context;
        private long _answers;

        public Editor(Context context)
        {
            _context = context;
            context.Changed += Read;
        }

        public string? Token { get; private set; }

        /// <summary>The request's text and style: what the editor was given.</summary>
        public string? Text { get; private set; }
        public JsonElement Style { get; private set; }

        /// <summary>What is typed and not applied; null when the editor shows the request's text.</summary>
        public string? Typed { get; private set; }

        private object Answered =>
            Style.ValueKind == JsonValueKind.Object && Style.TryGetProperty("tone", out var tone) ? (object)new { tone = tone.GetString() } : new { };

        private void Read()
        {
            if (_context.Get(NodeEditorKeys.Request) is not { } json) return;
            using var request = JsonDocument.Parse(json);
            var token = request.RootElement.GetProperty("token").GetString();
            if (token == Token) return;
            (Token, Typed) = (token, null);
            Text = request.RootElement.GetProperty("content").GetProperty("text").GetString();
            Style = request.RootElement.GetProperty("style").Clone();
            _context.Clear(NodeEditorKeys.Draft);
        }

        public void Type(string text)
        {
            Typed = text;
            _context.Set(NodeEditorKeys.Editing, Token!);
            _context.Set(NodeEditorKeys.Draft, JsonSerializer.Serialize(new { token = Token, content = new { text }, style = Answered }));
        }

        public void Apply() => _context.Set(NodeEditorKeys.Apply, JsonSerializer.Serialize(new
        {
            token = Token, n = ++_answers, field = "block.note", version = 2, nodeId = NoteWithAStyle.Node,
            content = new { text = Typed.ShouldNotBeNull() }, style = Answered
        }));
    }

    private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;
    private readonly Context _context = new();
    private readonly Editor _editor;
    private readonly NoteWithAStyle _api = new();
    private StudioSession _session = null!;
    private IRenderedComponent<ValueEditorHost> _host = null!;

    public StyleChangedMeanwhileInlineEditorTests()
    {
        _editor = new Editor(_context);
        Services.AddSingleton<IStudioPanels>(new Panels());
        Services.AddSingleton<IPageContext>(_context);
        Services.AddSingleton<IModuleDialogs>(new EditorDialogs());
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    protected override ValueTask DisposeAsyncCore()
    {
        CultureInfo.CurrentUICulture = _culture;
        return base.DisposeAsyncCore();
    }

    /// <summary>The post and the studio in one language. Not async: a culture set in an async method is gone after it.</summary>
    private void In(string culture)
    {
        CultureInfo.CurrentUICulture = new CultureInfo(culture);
        _api.Culture = culture;
    }

    /// <summary>Opens the note and types a text in the editor, without applying it.</summary>
    private async Task TypeAsync(string text)
    {
        _session = await _api.OpenAsync();
        _host = Render<ValueEditorHost>(p => p.Add(h => h.Session, _session).Add(h => h.ContentId, Note));
        _host.WaitForAssertion(() => _editor.Token.ShouldNotBeNull());
        await _host.InvokeAsync(() => _editor.Type(text));
    }

    /// <summary>The editor's Apply. Back when the host is done with the answer.</summary>
    private async Task ApplyAsync()
    {
        await _host.InvokeAsync(() => _editor.Apply());
        _host.WaitForAssertion(() => _context.Get(NodeEditorKeys.Apply).ShouldBeNull());
        await _host.InvokeAsync(() => { }); // the host sends its next request right after it cleared the answer
    }

    [Theory]
    [InlineData("en", "New body", "Body")]
    [InlineData("ar", "نص جديد", "النص")] // the post shows the text as its translation
    public async Task An_Apply_does_not_save_over_a_style_somebody_else_changed(string culture, string typed, string shown)
    {
        In(culture);
        await TypeAsync(typed);

        _api.SomebodySets("tone", "loud");
        await ApplyAsync();

        _session.Error.ShouldBe(_api.SomeoneChanged);
        _api.Style["tone"].ShouldBe("loud");
        _api.Text.ShouldBe(shown);
        var sent = _api.Saves.ShouldHaveSingleItem();
        NoteWithAStyle.Same(sent.GetProperty("style"), new { tone = "calm" });
        NoteWithAStyle.Same(sent.GetProperty("styleBefore"), new { tone = "calm", bleed = "full" });
    }

    /// <summary>A content with no style is shown as one with an empty style, not as one whose style is unknown.</summary>
    [Theory]
    [InlineData("en", "New body", "Body")]
    [InlineData("ar", "نص جديد", "النص")]
    public async Task Nor_over_a_style_somebody_else_set_on_a_content_that_had_none(string culture, string typed, string shown)
    {
        In(culture);
        _api.Style.Clear();
        await TypeAsync(typed);

        _api.SomebodySets("tone", "loud");
        await ApplyAsync();

        _session.Error.ShouldBe(_api.SomeoneChanged);
        _api.Style["tone"].ShouldBe("loud");
        _api.Text.ShouldBe(shown);
        NoteWithAStyle.Same(_api.Saves.ShouldHaveSingleItem().GetProperty("styleBefore"), new { });
    }

    /// <summary>The studio read the post again after the 409: the request comes with another token, and the style there is now.</summary>
    [Theory]
    [InlineData("en", "New body", "Body")]
    [InlineData("ar", "نص جديد", "النص")]
    public async Task The_editor_then_shows_the_new_style_in_place_of_what_was_typed(string culture, string typed, string shown)
    {
        In(culture);
        await TypeAsync(typed);
        var token = _editor.Token;
        _host.WaitForAssertion(() => _session.Problems.ShouldHaveSingleItem().Message.ShouldBe("Not this text."));

        _api.SomebodySets("tone", "loud");
        await ApplyAsync();

        _editor.Token.ShouldNotBe(token);
        _editor.Typed.ShouldBeNull();
        _editor.Text.ShouldBe(shown);
        NoteWithAStyle.Same(_editor.Style, new { tone = "loud", bleed = "full" });
        // Nothing holds what was typed now: its finding goes with it, and nothing waits to be applied.
        _session.Problems.ShouldBeEmpty();
        _session.RemovalBlockedReason(Note).ShouldBeNull();
    }

    [Theory]
    [InlineData("en", "New body")]
    [InlineData("ar", "نص جديد")]
    public async Task Typed_again_it_is_saved_against_the_new_style(string culture, string typed)
    {
        In(culture);
        await TypeAsync(typed);
        _api.SomebodySets("tone", "loud");
        await ApplyAsync();

        await _host.InvokeAsync(() => _editor.Type(typed));
        await ApplyAsync();

        _session.Error.ShouldBeNull();
        _api.Text.ShouldBe(typed);
        _api.Style["tone"].ShouldBe("loud");
        _api.Saves.Count.ShouldBe(2);
        NoteWithAStyle.Same(_api.Saves[1].GetProperty("style"), new { tone = "loud" });
        NoteWithAStyle.Same(_api.Saves[1].GetProperty("styleBefore"), new { tone = "loud", bleed = "full" });
    }

    /// <summary>The style that was shown goes as it was shown. That one of those is gone by now is for the server to let through.</summary>
    [Theory]
    [InlineData("en", "New body")]
    [InlineData("ar", "نص جديد")]
    public async Task An_Apply_after_somebody_removed_a_style_the_field_no_longer_has_saves_at_once(string culture, string typed)
    {
        In(culture);
        await TypeAsync(typed);

        _api.SomebodyRemoves("bleed");
        await ApplyAsync();

        _session.Error.ShouldBeNull();
        _api.Text.ShouldBe(typed);
        _api.Style.ShouldBe(new Dictionary<string, string> { ["tone"] = "calm" });
        NoteWithAStyle.Same(_api.Saves.ShouldHaveSingleItem().GetProperty("styleBefore"), new { tone = "calm", bleed = "full" });
    }
}

/// <summary>
/// A content's editor dialog (E2 / P28), open while somebody else changes the content's style. What it answers is compared
/// with the style it opened on, whether the studio has read the post again by the time it answers or not.
/// </summary>
public sealed class StyleChangedMeanwhileEditorDialogTests : IDisposable
{
    private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;
    private readonly NoteWithAStyle _api = new();
    private readonly TaskCompletionSource<DialogResult> _answer = new();
    private StudioSession _session = null!;
    private Task<bool> _editing = null!;

    public void Dispose() => CultureInfo.CurrentUICulture = _culture;

    /// <summary>The post and the studio in one language. Not async: a culture set in an async method is gone after it.</summary>
    private void In(string culture)
    {
        CultureInfo.CurrentUICulture = new CultureInfo(culture);
        _api.Culture = culture;
    }

    /// <summary>Opens the post and the note's editor dialog, which stays open until it is answered.</summary>
    private async Task OpenAsync()
    {
        _session = await _api.OpenAsync();
        var open = new TaskCompletionSource();
        var dialogs = Substitute.For<IModuleDialogs>();
        dialogs.IsAvailable(NodeEditorKeys.Dialog).Returns(true);
        dialogs.ShowAsync(default!, default, default, default).ReturnsForAnyArgs(_ =>
        {
            open.SetResult();
            return _answer.Task;
        });
        _editing = _session.OpenValueEditorAsync(dialogs, NoteWithAStyle.Note);
        await open.Task.WaitAsync(TimeSpan.FromSeconds(10), Xunit.TestContext.Current.CancellationToken);
    }

    /// <summary>The dialog closes with this text and this tone. True when they were saved.</summary>
    private Task<bool> AnswerAsync(string text, string tone)
    {
        _answer.SetResult(DialogResult.Ok(new { content = new { text }, style = new { tone } }));
        return _editing;
    }

    [Theory]
    [InlineData("en", false, "New body", "Body")]
    [InlineData("en", true, "New body", "Body")]
    [InlineData("ar", false, "نص جديد", "النص")]
    [InlineData("ar", true, "نص جديد", "النص")]
    public async Task What_the_dialog_answers_does_not_save_over_a_style_somebody_else_changed(string culture, bool heard, string typed, string shown)
    {
        In(culture);
        await OpenAsync();
        _api.SomebodySets("tone", "loud");
        if (heard) (await _session.ReloadPostAsync()).ShouldBeTrue(_session.Error);

        (await AnswerAsync(typed, "calm")).ShouldBeFalse();

        _session.Error.ShouldBe(_api.SomeoneChanged);
        _api.Style["tone"].ShouldBe("loud");
        _api.Text.ShouldBe(shown);
        NoteWithAStyle.Same(_api.Saves.ShouldHaveSingleItem().GetProperty("styleBefore"), new { tone = "calm", bleed = "full" });
    }

    [Theory]
    [InlineData("en", "New body", "Body")]
    [InlineData("ar", "نص جديد", "النص")]
    public async Task Nor_over_a_style_somebody_else_set_on_a_content_that_had_none(string culture, string typed, string shown)
    {
        In(culture);
        _api.Style.Clear();
        await OpenAsync();
        _api.SomebodySets("tone", "loud");

        (await AnswerAsync(typed, "calm")).ShouldBeFalse();

        _session.Error.ShouldBe(_api.SomeoneChanged);
        _api.Style["tone"].ShouldBe("loud");
        _api.Text.ShouldBe(shown);
        NoteWithAStyle.Same(_api.Saves.ShouldHaveSingleItem().GetProperty("styleBefore"), new { });
    }

    /// <summary>
    /// After somebody removed a value the field no longer has, the studio sends the dialog's answer again by itself, compared
    /// with the values left. It is still compared with the style the dialog opened on, not with the one there is by then.
    /// </summary>
    [Theory]
    [InlineData("en", "New body", "Body")]
    [InlineData("ar", "نص جديد", "النص")]
    public async Task Nor_when_the_answer_is_sent_again_after_a_value_was_removed(string culture, string typed, string shown)
    {
        In(culture);
        _api.Kicker = "Old kicker";
        await OpenAsync();
        _api.SomebodyRemovesTheKicker();
        _api.Saving = () =>
        {
            if (_api.Saves.Count == 2) _api.SomebodySets("tone", "loud"); // after the studio read the removal
        };

        (await AnswerAsync(typed, "calm")).ShouldBeFalse();

        _session.Error.ShouldBe(_api.SomeoneChanged);
        _api.Style["tone"].ShouldBe("loud");
        _api.Text.ShouldBe(shown);
        _api.Saves.Count.ShouldBe(2);
        foreach (var save in _api.Saves) NoteWithAStyle.Same(save.GetProperty("styleBefore"), new { tone = "calm", bleed = "full" });
    }

    [Theory]
    [InlineData("en", "New body")]
    [InlineData("ar", "نص جديد")]
    public async Task With_nobody_else_changing_the_style_the_one_chosen_in_the_dialog_is_saved(string culture, string typed)
    {
        In(culture);
        await OpenAsync();

        (await AnswerAsync(typed, "loud")).ShouldBeTrue(_session.Error);

        _api.Text.ShouldBe(typed);
        _api.Style["tone"].ShouldBe("loud");
        NoteWithAStyle.Same(_api.Saves.ShouldHaveSingleItem().GetProperty("styleBefore"), new { tone = "calm", bleed = "full" });
    }
}

/// <summary>The same dialog, opened from the studio's own values form: what shows where DynamicFields has no inline editor.</summary>
public sealed class StyleChangedMeanwhileFormDialogTests : BunitContext
{
    private const string Note = NoteWithAStyle.Note;

    private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;
    private readonly IModuleDialogs _dialogs = Substitute.For<IModuleDialogs>();
    private readonly TaskCompletionSource<DialogResult> _answer = new();
    private readonly NoteWithAStyle _api = new();
    private StudioSession _session = null!;

    public StyleChangedMeanwhileFormDialogTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(Substitute.For<IPageContext>());
        Services.AddSingleton(_dialogs);
        _dialogs.IsAvailable(ContentValuesForm.EditorDialog).Returns(true);
        _dialogs.ShowAsync(default!, default, default, default).ReturnsForAnyArgs(_answer.Task);
    }

    protected override ValueTask DisposeAsyncCore()
    {
        CultureInfo.CurrentUICulture = _culture;
        return base.DisposeAsyncCore();
    }

    /// <summary>The post and the studio in one language. Not async: a culture set in an async method is gone after it.</summary>
    private void In(string culture)
    {
        CultureInfo.CurrentUICulture = new CultureInfo(culture);
        _api.Culture = culture;
    }

    /// <summary>
    /// Opens the dialog from the form and closes it with this text and this tone, after <paramref name="meanwhile"/>
    /// happened to the note. <paramref name="heard"/>: the studio read the post again before the dialog closed.
    /// </summary>
    private async Task EditInTheDialogAsync(string text, string tone, bool heard, Action meanwhile)
    {
        _session = await _api.OpenAsync();
        var form = Render<ContentValuesForm>(p => p.Add(f => f.Session, _session).Add(f => f.ContentId, Note));

        var editing = form.Find(".cd-pg__wide-button").ClickAsync(new());
        meanwhile();
        if (heard)
        {
            await form.InvokeAsync(() => _session.ReloadPostAsync());
            _session.Error.ShouldBeNull();
            form.Render(p => p.Add(f => f.ContentId, Note)); // Properties renders the form again whenever the session changed
        }
        _answer.SetResult(DialogResult.Ok(new { content = new { text }, style = new { tone } }));
        await editing;
    }

    [Theory]
    [InlineData("en", false, "New body", "Body")]
    [InlineData("en", true, "New body", "Body")]
    [InlineData("ar", false, "نص جديد", "النص")]
    [InlineData("ar", true, "نص جديد", "النص")]
    public async Task What_the_dialog_answers_does_not_save_over_a_style_somebody_else_changed(string culture, bool heard, string typed, string shown)
    {
        In(culture);

        await EditInTheDialogAsync(typed, "calm", heard, () => _api.SomebodySets("tone", "loud"));

        _session.Error.ShouldBe(_api.SomeoneChanged);
        _api.Style["tone"].ShouldBe("loud");
        _api.Text.ShouldBe(shown);
        NoteWithAStyle.Same(_api.Saves.ShouldHaveSingleItem().GetProperty("styleBefore"), new { tone = "calm", bleed = "full" });
    }

    [Theory]
    [InlineData("en", "New body")]
    [InlineData("ar", "نص جديد")]
    public async Task With_nobody_else_changing_the_style_the_one_chosen_in_the_dialog_is_saved(string culture, string typed)
    {
        In(culture);

        await EditInTheDialogAsync(typed, "loud", heard: false, () => { });

        _session.Error.ShouldBeNull();
        _api.Text.ShouldBe(typed);
        _api.Style["tone"].ShouldBe("loud");
        NoteWithAStyle.Same(_api.Saves.ShouldHaveSingleItem().GetProperty("styleBefore"), new { tone = "calm", bleed = "full" });
    }
}
