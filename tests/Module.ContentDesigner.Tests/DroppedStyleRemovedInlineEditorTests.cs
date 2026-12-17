using System.Globalization;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.Module.ContentDesigner.Panels;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Share.All;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// DynamicFields' editor inline in Properties, with a value typed and a style chosen, neither applied, while somebody
/// else takes out a style the content's field no longer has. The editor shows none of those styles, and drops what was
/// typed and chosen when the request comes with another token: the request keeps its token then, and only then.
/// </summary>
public sealed class DroppedStyleRemovedInlineEditorTests : BunitContext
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

    /// <summary>
    /// DynamicFields' panel, as far as its contract with the host goes (NodeEditorRequest, ContentEditorState): on another
    /// token it shows the request's values and the style its field has, "tone", without what was typed and chosen; while
    /// the token stays it keeps both. Its answer carries the field's styles only.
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

        /// <summary>The request's values and style: what the editor was given, and what its Cancel puts back.</summary>
        public JsonElement Values { get; private set; }
        public JsonElement Style { get; private set; }

        /// <summary>What is typed and not applied; null when the editor shows the request's values.</summary>
        public string? Typed { get; private set; }

        /// <summary>What the field's style, "tone", is set to in the editor.</summary>
        public string? Tone { get; private set; }

        private void Read()
        {
            if (_context.Get(NodeEditorKeys.Request) is not { } json) return;
            using var request = JsonDocument.Parse(json);
            Values = request.RootElement.GetProperty("content").Clone();
            Style = request.RootElement.GetProperty("style").Clone();
            var token = request.RootElement.GetProperty("token").GetString();
            if (token == Token) return;
            (Token, Typed) = (token, null);
            Tone = Style.TryGetProperty("tone", out var tone) ? tone.GetString() : null;
        }

        public void Type(string text, string tone)
        {
            (Typed, Tone) = (text, tone);
            _context.Set(NodeEditorKeys.Editing, Token!);
            _context.Set(NodeEditorKeys.Draft, JsonSerializer.Serialize(new { token = Token, content = new { text }, style = new { tone } }));
        }

        public void Apply(string token, string text, string tone) => _context.Set(NodeEditorKeys.Apply, JsonSerializer.Serialize(new
        {
            token, n = ++_answers, field = "block.note", version = 2, nodeId = NoteWithDroppedValues.Node, content = new { text }, style = new { tone }
        }));
    }

    private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;
    private readonly Context _context = new();
    private readonly Editor _editor;
    private readonly NoteWithDroppedValues _api = new();
    private StudioSession _session = null!;
    private IRenderedComponent<ValueEditorHost> _host = null!;

    public DroppedStyleRemovedInlineEditorTests()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("en");
        // The note's field has the style "tone". "bleed" and "span" are styles it no longer has.
        _api.DefinedStyles.Add("tone");
        _api.Style["tone"] = "calm";
        _api.Style["bleed"] = "full";
        _api.Style["span"] = "half";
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

    /// <summary>Opens the note, types a text and chooses the tone "loud". Neither is applied.</summary>
    private async Task TypeAsync(string text = "New body", string culture = "en")
    {
        _api.Culture = culture;
        _session = await _api.OpenAsync();
        _session.Culture.ShouldBe(culture);
        _host = Render<ValueEditorHost>(p => p.Add(h => h.Session, _session).Add(h => h.ContentId, Note));
        _host.WaitForAssertion(() => _editor.Token.ShouldNotBeNull());
        await _host.InvokeAsync(() => _editor.Type(text, "loud"));
    }

    /// <summary>The studio hears that the content changed. Properties renders the editor's host again whenever the session changed.</summary>
    private async Task ReadAgainAsync()
    {
        await _host.InvokeAsync(() => _session.ReloadPostAsync());
        _session.Error.ShouldBeNull();
        _host.Render(p => p.Add(h => h.ContentId, Note));
    }

    private void SomebodyRemoves(string style)
    {
        _api.Style.Remove(style).ShouldBeTrue();
        _api.Revision++;
    }

    /// <summary>The editor's Apply: what is typed and chosen, for the request it shows. Back when the host is done with the answer.</summary>
    private Task ApplyAsync() => ApplyAsync(_editor.Token!, _editor.Typed.ShouldNotBeNull(), _editor.Tone.ShouldNotBeNull());

    private async Task ApplyAsync(string token, string text, string tone)
    {
        await _host.InvokeAsync(() => _editor.Apply(token, text, tone));
        _host.WaitForAssertion(() => _context.Get(NodeEditorKeys.Apply).ShouldBeNull());
        await _host.InvokeAsync(() => { }); // the host sends its next request right after it cleared the answer
    }

    private static void Same(JsonElement actual, object expected) =>
        JsonElement.DeepEquals(actual, JsonSerializer.SerializeToElement(expected)).ShouldBeTrue(actual.GetRawText());

    /// <summary>The style Content holds for the note.</summary>
    private void Holds(object style) => Same(JsonSerializer.SerializeToElement(_api.Style), style);

    [Theory]
    [InlineData("en", "New body", "Body")]
    [InlineData("ar", "نص جديد", "النص")] // the post shows the values as their translations
    public async Task What_is_typed_stays_when_somebody_else_removes_the_style(string culture, string typed, string shown)
    {
        await TypeAsync(typed, culture);
        var token = _editor.Token;

        SomebodyRemoves("bleed");
        await ReadAgainAsync();

        _editor.Typed.ShouldBe(typed);
        _editor.Tone.ShouldBe("loud");
        _editor.Token.ShouldBe(token);
        _editor.Values.GetProperty("text").GetString().ShouldBe(shown);
        Same(_editor.Style, new { tone = "calm", span = "half" });
    }

    [Theory]
    [InlineData("en", "New body", "Body")]
    [InlineData("ar", "نص جديد", "النص")]
    public async Task Apply_then_saves_both_without_the_style(string culture, string typed, string shown)
    {
        await TypeAsync(typed, culture);
        SomebodyRemoves("bleed");
        await ReadAgainAsync();

        await ApplyAsync();

        _session.Error.ShouldBeNull();
        var sent = _api.Saves.ShouldHaveSingleItem();
        Same(sent.GetProperty("values"), new { text = typed });
        sent.GetProperty("before").GetProperty("text").GetString().ShouldBe(shown);
        Same(sent.GetProperty("style"), new { tone = "loud" });
        (culture == "ar" ? _api.Arabic : _api.Values)["text"].ShouldBe(typed);
        Holds(new { tone = "loud", span = "half" });
    }

    /// <summary>
    /// A removal of a style leaves the values as they were, which is all a save is compared with: the server takes this
    /// Apply at once. The answer carries the field's styles, so the removed one does not come back with it.
    /// </summary>
    [Theory]
    [InlineData("en", "New body")]
    [InlineData("ar", "نص جديد")]
    public async Task An_Apply_before_the_studio_heard_of_the_removal_saves_both_without_the_style(string culture, string typed)
    {
        await TypeAsync(typed, culture);
        SomebodyRemoves("bleed");

        await ApplyAsync();

        _session.Error.ShouldBeNull();
        Same(_api.Saves.ShouldHaveSingleItem().GetProperty("style"), new { tone = "loud" });
        (culture == "ar" ? _api.Arabic : _api.Values)["text"].ShouldBe(typed);
        Holds(new { tone = "loud", span = "half" });
    }

    [Fact]
    public async Task It_stays_when_the_next_such_style_goes_too()
    {
        await TypeAsync();

        SomebodyRemoves("bleed");
        await ReadAgainAsync();
        SomebodyRemoves("span");
        await ReadAgainAsync();

        _editor.Typed.ShouldBe("New body");
        await ApplyAsync();
        Holds(new { tone = "loud" });
    }

    [Fact]
    public async Task It_stays_when_that_was_the_only_style_the_content_held()
    {
        _api.Style.Remove("tone");
        _api.Style.Remove("span");
        await TypeAsync();

        SomebodyRemoves("bleed");
        await ReadAgainAsync();

        _editor.Typed.ShouldBe("New body");
        Same(_editor.Style, new { });
    }

    [Fact]
    public async Task It_stays_when_a_value_the_field_no_longer_has_goes_with_the_style()
    {
        await TypeAsync();

        _api.Values.Remove("kicker");
        SomebodyRemoves("bleed");
        await ReadAgainAsync();

        _editor.Typed.ShouldBe("New body");
        await ApplyAsync();
        _session.Error.ShouldBeNull();
        Same(_api.Saves.ShouldHaveSingleItem().GetProperty("before"), new { text = "Body", byline = "Mona" });
        Holds(new { tone = "loud", span = "half" });
    }

    /// <summary>Properties renders for many other reasons: a check's findings, a lock, the selection's own panes.</summary>
    [Fact]
    public async Task It_stays_when_Properties_renders_again_after_the_removal()
    {
        await TypeAsync();
        SomebodyRemoves("bleed");
        await ReadAgainAsync();

        _host.Render(p => p.Add(h => h.ContentId, Note));
        _host.Render(p => p.Add(h => h.ContentId, Note));

        _editor.Typed.ShouldBe("New body");
    }

    /// <summary>Only the removal is let through: with anything else, the editor shows what the post has now.</summary>
    [Theory]
    [InlineData("a style of the field was changed")]
    [InlineData("a style of the field was taken out")]
    [InlineData("another style the field no longer has was changed")]
    [InlineData("another style the field no longer has came")]
    [InlineData("a value of the field was changed")]
    [InlineData("the content moved to another version of its field")]
    public async Task Another_change_shows_in_place_of_what_is_typed(string change)
    {
        await TypeAsync();
        var token = _editor.Token!;

        SomebodyRemoves("bleed");
        switch (change)
        {
            case "a style of the field was changed": _api.Style["tone"] = "muted"; break;
            case "a style of the field was taken out": _api.Style.Remove("tone"); break;
            case "another style the field no longer has was changed": _api.Style["span"] = "full"; break;
            case "another style the field no longer has came": _api.Style["shadow"] = "deep"; break;
            case "a value of the field was changed": _api.Values["text"] = "Somebody else's"; break;
            case "the content moved to another version of its field": _api.FieldVersion = 3; break;
            default: throw new ArgumentOutOfRangeException(nameof(change));
        }
        await ReadAgainAsync();

        _editor.Token.ShouldNotBe(token);
        _editor.Typed.ShouldBeNull();
        Same(_editor.Values, _api.Values);
        Same(_editor.Style, _api.Style);

        // An answer to the request from before is not saved.
        await ApplyAsync(token, "New body", "loud");
        _api.Saves.ShouldBeEmpty();
    }

    [Fact]
    public async Task So_does_the_style_itself_when_it_is_changed_and_not_removed()
    {
        await TypeAsync();
        var token = _editor.Token;

        _api.Style["bleed"] = "none";
        _api.Revision++;
        await ReadAgainAsync();

        _editor.Token.ShouldNotBe(token);
        _editor.Typed.ShouldBeNull();
    }

    /// <summary>A value and a style of one name have nothing to do with each other: the kicker the field dropped is a value.</summary>
    [Fact]
    public async Task So_does_a_style_of_the_field_going_that_has_the_name_of_a_value_it_no_longer_has()
    {
        _api.DefinedStyles.Add("kicker");
        _api.Style["kicker"] = "bold";
        await TypeAsync();
        var token = _editor.Token;

        SomebodyRemoves("kicker");
        await ReadAgainAsync();

        _editor.Token.ShouldNotBe(token);
        _editor.Typed.ShouldBeNull();
    }

    [Fact]
    public async Task So_does_a_value_of_the_field_going_that_has_the_name_of_a_style_it_no_longer_has()
    {
        _api.Style["text"] = "wide";
        await TypeAsync();
        var token = _editor.Token;

        _api.Values.Remove("text");
        _api.Revision++;
        await ReadAgainAsync();

        _editor.Token.ShouldNotBe(token);
        _editor.Typed.ShouldBeNull();
    }

    [Fact]
    public async Task So_does_a_change_that_comes_after_a_removal()
    {
        await TypeAsync();
        SomebodyRemoves("bleed");
        await ReadAgainAsync();

        _api.Style["tone"] = "muted";
        _api.Revision++;
        await ReadAgainAsync();

        _editor.Typed.ShouldBeNull();
        Same(_editor.Style, new { tone = "muted", span = "half" });
    }
}
