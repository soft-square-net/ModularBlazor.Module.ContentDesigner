using System.Globalization;
using System.Net;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.Module.ContentDesigner.Panels;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Share.All;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// DynamicFields' editor inline in Properties, with a value typed and not applied while somebody else takes out a value
/// the content's field no longer has. The editor shows none of those values, and drops what was typed when the request
/// comes with another token: the request keeps its token then, and only then.
/// </summary>
public sealed class DroppedValueRemovedInlineEditorTests : BunitContext
{
    private const string Note = NoteWithDroppedValues.Note;
    private const string SomeoneChanged = "Someone changed this content in Content meanwhile; it is reloaded. Edit it again.";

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
    /// DynamicFields' panel, as far as its contract with the host goes (NodeEditorRequest): it keeps what is typed while
    /// the request's token stays, and shows the request's values without it when another token comes.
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

        /// <summary>The request's values: what the editor was given, and what its Cancel puts back.</summary>
        public JsonElement Values { get; private set; }

        /// <summary>What is typed and not applied; null when the editor shows the request's values.</summary>
        public string? Typed { get; private set; }

        private void Read()
        {
            if (_context.Get(NodeEditorKeys.Request) is not { } json) return;
            using var request = JsonDocument.Parse(json);
            Values = request.RootElement.GetProperty("content").Clone();
            var token = request.RootElement.GetProperty("token").GetString();
            if (token != Token) (Token, Typed) = (token, null);
        }

        public void Type(string text)
        {
            Typed = text;
            _context.Set(NodeEditorKeys.Editing, Token!);
            _context.Set(NodeEditorKeys.Draft, JsonSerializer.Serialize(new { token = Token, content = new { text }, style = new { } }));
        }

        public void Apply(string token, string text) => _context.Set(NodeEditorKeys.Apply, JsonSerializer.Serialize(new
        {
            token, n = ++_answers, field = "block.note", version = 2, nodeId = NoteWithDroppedValues.Node, content = new { text }, style = new { }
        }));
    }

    /// <summary>A values save as the server takes it: a conflict when the values sent as shown are not what the post shows now.</summary>
    private sealed class Server(NoteWithDroppedValues api) : DelegatingHandler(api)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/values", StringComparison.Ordinal))
            {
                using var sent = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                var shown = api.Values.ToDictionary(v => v.Key, v => api.Culture == "ar" ? api.Arabic.GetValueOrDefault(v.Key, v.Value) : v.Value);
                if (!JsonElement.DeepEquals(sent.RootElement.GetProperty("before"), JsonSerializer.SerializeToElement(shown)))
                    return new HttpResponseMessage(HttpStatusCode.Conflict)
                    {
                        Content = new StringContent("""{"status":409,"detail":"The content changed in Content."}""", System.Text.Encoding.UTF8, "application/json")
                    };
            }
            return await base.SendAsync(request, ct);
        }
    }

    private sealed class NoDrafts : IDraftStore
    {
        public Task<bool> SaveAsync(string key, StoredDraft draft) => Task.FromResult(true);
        public Task<StoredDraft?> LoadAsync(string key) => Task.FromResult<StoredDraft?>(null);
        public Task RemoveAsync(string key) => Task.CompletedTask;
    }

    private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;
    private readonly Context _context = new();
    private readonly Editor _editor;
    private readonly NoteWithDroppedValues _api = new();
    private StudioSession _session = null!;
    private IRenderedComponent<ValueEditorHost> _host = null!;

    public DroppedValueRemovedInlineEditorTests()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("en");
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

    private async Task TypeAsync(string text, string culture = "en")
    {
        _api.Culture = culture;
        var client = new ContentDesignerClient(new HttpClient(new Server(_api)) { BaseAddress = new Uri("http://localhost/") });
        _session = new StudioSession(NoteWithDroppedValues.Post, () => client, e => e.Message, (_, _) => ValueTask.CompletedTask, new NoDrafts(), "editor-1")
        {
            CheckDelay = TimeSpan.Zero
        };
        (await _session.OpenAsync()).ShouldBeTrue(_session.Error);
        _session.Culture.ShouldBe(culture);
        _host = Render<ValueEditorHost>(p => p.Add(h => h.Session, _session).Add(h => h.ContentId, Note));
        _host.WaitForAssertion(() => _editor.Token.ShouldNotBeNull());
        await _host.InvokeAsync(() => _editor.Type(text));
    }

    /// <summary>The studio hears that the content changed. Properties renders the editor's host again whenever the session changed.</summary>
    private async Task ReadAgainAsync()
    {
        await _host.InvokeAsync(() => _session.ReloadPostAsync());
        _session.Error.ShouldBeNull();
        _host.Render(p => p.Add(h => h.ContentId, Note));
    }

    private void SomebodyRemoves(string key)
    {
        _api.Values.Remove(key);
        _api.Arabic.Remove(key); // Content drops its translations with it
        _api.Revision++;
    }

    /// <summary>The editor's Apply: what is typed, for the request it shows. Back when the host is done with the answer.</summary>
    private Task ApplyAsync() => ApplyAsync(_editor.Token!, _editor.Typed.ShouldNotBeNull());

    private async Task ApplyAsync(string token, string text)
    {
        await _host.InvokeAsync(() => _editor.Apply(token, text));
        _host.WaitForAssertion(() => _context.Get(NodeEditorKeys.Apply).ShouldBeNull());
        await _host.InvokeAsync(() => { }); // the host sends its next request right after it cleared the answer
    }

    private static void Same(JsonElement actual, object expected) =>
        JsonElement.DeepEquals(actual, JsonSerializer.SerializeToElement(expected)).ShouldBeTrue(actual.GetRawText());

    [Theory]
    [InlineData("en", "New body", "Body")]
    [InlineData("ar", "نص جديد", "النص")] // the post shows the values as their translations
    public async Task What_is_typed_stays_when_somebody_else_removes_the_value(string culture, string typed, string shown)
    {
        await TypeAsync(typed, culture);
        var token = _editor.Token;

        SomebodyRemoves("kicker");
        await ReadAgainAsync();

        _editor.Typed.ShouldBe(typed);
        _editor.Token.ShouldBe(token);
        Same(_editor.Values, new { text = shown, byline = "Mona" });
    }

    [Theory]
    [InlineData("en", "New body", "Body")]
    [InlineData("ar", "نص جديد", "النص")]
    public async Task Apply_then_saves_it_against_the_values_the_post_shows_now(string culture, string typed, string shown)
    {
        await TypeAsync(typed, culture);
        SomebodyRemoves("kicker");
        await ReadAgainAsync();

        await ApplyAsync();

        _session.Error.ShouldBeNull();
        var sent = _api.Saves.ShouldHaveSingleItem();
        Same(sent.GetProperty("values"), new { text = typed });
        Same(sent.GetProperty("before"), new { text = shown, byline = "Mona" });
        (culture == "ar" ? _api.Arabic : _api.Values)["text"].ShouldBe(typed);
        _api.Values.ContainsKey("kicker").ShouldBeFalse();
    }

    /// <summary>The server answers that the content changed, the studio reads the post again, and the typing is still there.</summary>
    [Theory]
    [InlineData("en", "New body")]
    [InlineData("ar", "نص جديد")]
    public async Task An_Apply_before_the_studio_heard_of_the_removal_is_saved_by_the_next_one(string culture, string typed)
    {
        await TypeAsync(typed, culture);
        SomebodyRemoves("kicker");

        await ApplyAsync();
        _session.Error.ShouldBe(SomeoneChanged);
        _api.Saves.ShouldBeEmpty();
        _editor.Typed.ShouldBe(typed);

        await ApplyAsync();

        _session.Error.ShouldBeNull();
        _api.Saves.Count.ShouldBe(1);
        (culture == "ar" ? _api.Arabic : _api.Values)["text"].ShouldBe(typed);
    }

    [Fact]
    public async Task It_stays_when_the_next_such_value_goes_too()
    {
        await TypeAsync("New body");

        SomebodyRemoves("kicker");
        await ReadAgainAsync();
        SomebodyRemoves("byline");
        await ReadAgainAsync();

        _editor.Typed.ShouldBe("New body");
        await ApplyAsync();
        Same(_api.Saves.ShouldHaveSingleItem().GetProperty("before"), new { text = "Body" });
    }

    /// <summary>Properties renders for many other reasons: a check's findings, a lock, the selection's own panes.</summary>
    [Fact]
    public async Task It_stays_when_Properties_renders_again_after_the_removal()
    {
        await TypeAsync("New body");
        SomebodyRemoves("kicker");
        await ReadAgainAsync();

        _host.Render(p => p.Add(h => h.ContentId, Note));
        _host.Render(p => p.Add(h => h.ContentId, Note));

        _editor.Typed.ShouldBe("New body");
    }

    /// <summary>Only the removal is let through: with anything else, the editor shows what the post has now.</summary>
    [Theory]
    [InlineData("a value of the field was changed")]
    [InlineData("a value of the field was emptied")]
    [InlineData("another value the field no longer has was changed")]
    [InlineData("another value the field no longer has came")]
    [InlineData("the style changed")]
    [InlineData("the content moved to another version of its field")]
    public async Task Another_change_shows_in_place_of_what_is_typed(string change)
    {
        await TypeAsync("New body");
        var token = _editor.Token!;

        SomebodyRemoves("kicker");
        switch (change)
        {
            case "a value of the field was changed": _api.Values["text"] = "Somebody else's"; break;
            case "a value of the field was emptied": _api.Values.Remove("text"); break;
            case "another value the field no longer has was changed": _api.Values["byline"] = "Somebody else's"; break;
            case "another value the field no longer has came": _api.Values["colour"] = "red"; break;
            case "the style changed": _api.Style["tone"] = "dark"; break;
            case "the content moved to another version of its field": _api.FieldVersion = 3; break;
            default: throw new ArgumentOutOfRangeException(nameof(change));
        }
        await ReadAgainAsync();

        _editor.Token.ShouldNotBe(token);
        _editor.Typed.ShouldBeNull();
        Same(_editor.Values, _api.Values);

        // An answer to the request from before is not saved.
        await ApplyAsync(token, "New body");
        _api.Saves.ShouldBeEmpty();
    }

    [Fact]
    public async Task So_does_the_value_itself_when_it_is_changed_and_not_removed()
    {
        await TypeAsync("New body");
        var token = _editor.Token;

        _api.Values["kicker"] = "Somebody else's";
        _api.Revision++;
        await ReadAgainAsync();

        _editor.Token.ShouldNotBe(token);
        _editor.Typed.ShouldBeNull();
    }

    /// <summary>The kicker is still held, and shows in the post's own language: its translation going is no removal.</summary>
    [Fact]
    public async Task So_does_a_translation_of_the_value_going_without_it()
    {
        await TypeAsync("نص جديد", "ar");
        var token = _editor.Token;

        _api.Arabic.Remove("kicker");
        await ReadAgainAsync();

        _editor.Token.ShouldNotBe(token);
        _editor.Typed.ShouldBeNull();
    }

    [Fact]
    public async Task So_does_a_change_that_comes_after_a_removal()
    {
        await TypeAsync("New body");
        SomebodyRemoves("kicker");
        await ReadAgainAsync();

        _api.Values["text"] = "Somebody else's";
        _api.Revision++;
        await ReadAgainAsync();

        _editor.Typed.ShouldBeNull();
        Same(_editor.Values, new { text = "Somebody else's", byline = "Mona" });
    }

    [Fact]
    public async Task An_Apply_before_the_studio_heard_of_another_change_saves_nothing()
    {
        await TypeAsync("New body");
        SomebodyRemoves("kicker");
        _api.Values["text"] = "Somebody else's";

        await ApplyAsync();

        _session.Error.ShouldBe(SomeoneChanged);
        _api.Saves.ShouldBeEmpty();
        _api.Values["text"].ShouldBe("Somebody else's");
        _editor.Typed.ShouldBeNull();
    }

    /// <summary>The values of the one selected next are those left of the note's. It is another content all the same.</summary>
    [Fact]
    public async Task Another_content_does_not_get_what_was_typed_for_this_one()
    {
        _api.Twin = true;
        await TypeAsync("New body");
        var token = _editor.Token;

        _host.Render(p => p.Add(h => h.ContentId, NoteWithDroppedValues.TwinNote));

        _editor.Token.ShouldNotBe(token);
        _editor.Typed.ShouldBeNull();
    }
}
