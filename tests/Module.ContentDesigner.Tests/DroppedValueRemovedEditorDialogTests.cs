using System.Globalization;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.Module.ContentDesigner.Panels;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Share.All;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// A content's editor dialog (E2 / P28) that is open while somebody else takes out a value the content's field no longer
/// has. The removal changes the values a save is compared with, and the dialog is closed by the time Content answers, so a
/// save refused for it takes what was typed with it. The studio may have read the post again when the dialog answers, or
/// not yet.
/// </summary>
public sealed class DroppedValueRemovedEditorDialogTests : IDisposable
{
    private const string Note = NoteWithDroppedValues.Note;
    private const string SomeoneChanged = "Someone changed this content in Content meanwhile; it is reloaded. Edit it again.";

    /// <summary>The note's API, with something to happen as a values save arrives.</summary>
    private sealed class Api(NoteWithDroppedValues note) : DelegatingHandler(note)
    {
        public Action Saving { get; set; } = () => { };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/values", StringComparison.Ordinal)) Saving();
            return base.SendAsync(request, ct);
        }
    }

    private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;
    private readonly NoteWithDroppedValues _note = new();
    private readonly Api _api;
    private readonly List<string> _toasts = [];
    private readonly TaskCompletionSource<DialogResult> _answer = new();
    private StudioSession _session = null!;
    private Task<bool> _editing = null!;

    public DroppedValueRemovedEditorDialogTests()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("en");
        _api = new Api(_note);
    }

    public void Dispose() => CultureInfo.CurrentUICulture = _culture;

    /// <summary>Opens the post and the note's editor dialog, which stays open until <see cref="AnswerAsync"/>.</summary>
    private async Task OpenAsync(string culture = "en")
    {
        _note.Culture = culture;
        var client = new ContentDesignerClient(new HttpClient(_api) { BaseAddress = new Uri("http://localhost/") });
        _session = new StudioSession(NoteWithDroppedValues.Post, () => client, e => e.Message, (message, _) =>
        {
            _toasts.Add(message);
            return ValueTask.CompletedTask;
        }) { CheckDelay = TimeSpan.Zero };
        (await _session.OpenAsync()).ShouldBeTrue(_session.Error);
        _session.Culture.ShouldBe(culture);

        var open = new TaskCompletionSource();
        var dialogs = Substitute.For<IModuleDialogs>();
        dialogs.IsAvailable(NodeEditorKeys.Dialog).Returns(true);
        dialogs.ShowAsync(default!, default, default, default).ReturnsForAnyArgs(_ =>
        {
            open.SetResult();
            return _answer.Task;
        });
        _editing = _session.OpenValueEditorAsync(dialogs, Note);
        await open.Task.WaitAsync(TimeSpan.FromSeconds(10), Xunit.TestContext.Current.CancellationToken);
    }

    private void SomebodyRemoves(string key)
    {
        _note.Values.Remove(key);
        _note.Arabic.Remove(key); // Content drops its translations with it
        _note.Revision++;
    }

    /// <summary>The studio hears that the content changed, or has not heard of it yet.</summary>
    private async Task ReadAgainAsync(bool heard = true)
    {
        if (heard) (await _session.ReloadPostAsync()).ShouldBeTrue(_session.Error);
    }

    /// <summary>The dialog closes with these values, and with this style or none set. True when they were saved.</summary>
    private Task<bool> AnswerAsync(object content, object? style = null)
    {
        _answer.SetResult(DialogResult.Ok(new { content, style = style ?? new { } }));
        return _editing;
    }

    private static void Same(JsonElement actual, object expected) =>
        JsonElement.DeepEquals(actual, JsonSerializer.SerializeToElement(expected)).ShouldBeTrue(actual.GetRawText());

    [Theory]
    [InlineData("en", false, "New body", "Body")]
    [InlineData("en", true, "New body", "Body")]
    [InlineData("ar", false, "نص جديد", "النص")] // the post shows the values as their translations
    [InlineData("ar", true, "نص جديد", "النص")]
    public async Task What_the_dialog_answers_is_saved_without_the_value_somebody_else_removed(string culture, bool heard, string typed, string shown)
    {
        await OpenAsync(culture);
        SomebodyRemoves("kicker");
        await ReadAgainAsync(heard);

        (await AnswerAsync(new { text = typed })).ShouldBeTrue(_session.Error);

        _session.Error.ShouldBeNull();
        _toasts.ShouldBe(["The content is saved."]);
        (culture == "ar" ? _note.Arabic : _note.Values)["text"].ShouldBe(typed);
        _note.Values.ContainsKey("kicker").ShouldBeFalse();
        // Once when the studio had heard of the removal. Otherwise Content says so first, and the answer is sent again.
        _note.Saves.Count.ShouldBe(heard ? 1 : 2);
        Same(_note.Saves[^1].GetProperty("before"), new { text = shown, byline = "Mona" });
    }

    /// <summary>A field's own dialog may answer with everything it was given. Content refuses a value nobody holds.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task So_is_an_answer_that_still_carries_the_value(bool heard)
    {
        await OpenAsync();
        SomebodyRemoves("kicker");
        await ReadAgainAsync(heard);

        (await AnswerAsync(new { text = "New body", kicker = "Old kicker", byline = "Mona" })).ShouldBeTrue(_session.Error);

        Same(_note.Saves[^1].GetProperty("values"), new { text = "New body", byline = "Mona" });
        _note.Values["text"].ShouldBe("New body");
        _note.Values.ContainsKey("kicker").ShouldBeFalse();
    }

    [Fact]
    public async Task So_is_it_when_the_next_such_value_goes_after_the_studio_read_the_post()
    {
        await OpenAsync();
        SomebodyRemoves("kicker");
        await ReadAgainAsync();
        SomebodyRemoves("byline");

        (await AnswerAsync(new { text = "New body" })).ShouldBeTrue(_session.Error);

        _note.Values["text"].ShouldBe("New body");
        _note.Saves.Count.ShouldBe(2);
        Same(_note.Saves[^1].GetProperty("before"), new { text = "Body" });
    }

    /// <summary>"bleed" is a style Content holds for the note and the note's field no longer has, as the kicker is a value.</summary>
    private void SomebodyRemovesTheStyle()
    {
        _note.Style.Remove("bleed").ShouldBeTrue();
        _note.Revision++;
    }

    [Theory]
    [InlineData("en", false, "New body")]
    [InlineData("en", true, "New body")]
    [InlineData("ar", false, "نص جديد")]
    [InlineData("ar", true, "نص جديد")]
    public async Task So_is_it_when_they_removed_a_style_the_field_no_longer_has_too(string culture, bool heard, string typed)
    {
        _note.Style["bleed"] = "full";
        await OpenAsync(culture);
        SomebodyRemoves("kicker");
        SomebodyRemovesTheStyle();
        await ReadAgainAsync(heard);

        (await AnswerAsync(new { text = typed })).ShouldBeTrue(_session.Error);

        _session.Error.ShouldBeNull();
        _toasts.ShouldBe(["The content is saved."]);
        (culture == "ar" ? _note.Arabic : _note.Values)["text"].ShouldBe(typed);
        _note.Values.ContainsKey("kicker").ShouldBeFalse();
        _note.Style.ShouldBeEmpty();
        _note.Saves.Count.ShouldBe(heard ? 1 : 2);
    }

    /// <summary>The studio read the post again between the two removals: it knows of the first and not of the second.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task So_is_it_when_the_studio_has_read_only_one_of_the_two_removals(bool styleFirst)
    {
        _note.Style["bleed"] = "full";
        await OpenAsync();
        Action theValue = () => SomebodyRemoves("kicker"), theStyle = SomebodyRemovesTheStyle;
        (styleFirst ? theStyle : theValue)();
        await ReadAgainAsync();
        (styleFirst ? theValue : theStyle)();

        (await AnswerAsync(new { text = "New body" })).ShouldBeTrue(_session.Error);

        _note.Values["text"].ShouldBe("New body");
        _note.Values.ContainsKey("kicker").ShouldBeFalse();
        _note.Style.ShouldBeEmpty();
    }

    /// <summary>A field's own dialog may answer with everything it was given. A save takes a style nobody holds as sent.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task So_is_an_answer_that_still_carries_both_and_neither_comes_back(bool heard)
    {
        _note.DefinedStyles.Add("tone");
        _note.Style["tone"] = "calm";
        _note.Style["bleed"] = "full";
        await OpenAsync();
        SomebodyRemoves("kicker");
        SomebodyRemovesTheStyle();
        await ReadAgainAsync(heard);

        (await AnswerAsync(new { text = "New body", kicker = "Old kicker", byline = "Mona" }, new { tone = "loud", bleed = "full" }))
            .ShouldBeTrue(_session.Error);

        Same(_note.Saves[^1].GetProperty("values"), new { text = "New body", byline = "Mona" });
        Same(_note.Saves[^1].GetProperty("style"), new { tone = "loud" });
        _note.Values.ContainsKey("kicker").ShouldBeFalse();
        _note.Style.Keys.ShouldBe(["tone"]);
    }

    public static TheoryData<string, bool> OtherStyleChanges()
    {
        var data = new TheoryData<string, bool>();
        foreach (var change in new[]
                 {
                     "a style of the field was changed", "a style of the field was taken out",
                     "another style the field no longer has was changed", "another style the field no longer has came"
                 })
        {
            data.Add(change, false);
            data.Add(change, true);
        }
        return data;
    }

    /// <summary>Only the two removals are let through.</summary>
    [Theory]
    [MemberData(nameof(OtherStyleChanges))]
    public async Task Nothing_is_saved_over_a_style_somebody_changed_besides_the_two_removals(string change, bool heard)
    {
        _note.DefinedStyles.Add("tone");
        _note.Style["tone"] = "calm";
        _note.Style["bleed"] = "full";
        _note.Style["span"] = "half"; // another one the field no longer has
        await OpenAsync();
        SomebodyRemoves("kicker");
        SomebodyRemovesTheStyle();
        switch (change)
        {
            case "a style of the field was changed": _note.Style["tone"] = "dark"; break;
            case "a style of the field was taken out": _note.Style.Remove("tone"); break;
            case "another style the field no longer has was changed": _note.Style["span"] = "full"; break;
            case "another style the field no longer has came": _note.Style["shadow"] = "deep"; break;
            default: throw new ArgumentOutOfRangeException(nameof(change));
        }
        var theirs = JsonSerializer.Serialize(new { _note.Values, _note.Style });
        await ReadAgainAsync(heard);

        (await AnswerAsync(new { text = "New body" }, new { tone = "calm" })).ShouldBeFalse();

        _session.Error.ShouldBe(SomeoneChanged);
        JsonSerializer.Serialize(new { _note.Values, _note.Style }).ShouldBe(theirs);
        _note.Saves.ShouldHaveSingleItem(); // refused, and not sent again
    }

    public static TheoryData<string, bool> OtherChanges()
    {
        var data = new TheoryData<string, bool>();
        foreach (var change in new[]
                 {
                     "a value of the field was changed", "a value of the field was emptied",
                     "another value the field no longer has was changed", "another value the field no longer has came",
                     "the style changed", "the content moved to another version of its field"
                 })
        {
            data.Add(change, false);
            data.Add(change, true);
        }
        return data;
    }

    /// <summary>Only the removal is let through.</summary>
    [Theory]
    [MemberData(nameof(OtherChanges))]
    public async Task Nothing_is_saved_over_what_somebody_changed_besides(string change, bool heard)
    {
        await OpenAsync();
        SomebodyRemoves("kicker");
        switch (change)
        {
            case "a value of the field was changed": _note.Values["text"] = "Somebody else's"; break;
            case "a value of the field was emptied": _note.Values.Remove("text"); break;
            case "another value the field no longer has was changed": _note.Values["byline"] = "Somebody else's"; break;
            case "another value the field no longer has came": _note.Values["colour"] = "red"; break;
            case "the style changed":
                _note.DefinedStyles.Add("tone");
                _note.Style["tone"] = "dark";
                break;
            case "the content moved to another version of its field": _note.FieldVersion = 3; break;
            default: throw new ArgumentOutOfRangeException(nameof(change));
        }
        var theirs = JsonSerializer.Serialize(new { _note.Values, _note.Style });
        await ReadAgainAsync(heard);

        (await AnswerAsync(new { text = "New body" })).ShouldBeFalse();

        _session.Error.ShouldBe(SomeoneChanged);
        JsonSerializer.Serialize(new { _note.Values, _note.Style }).ShouldBe(theirs);
        _note.Saves.ShouldHaveSingleItem(); // refused, and not sent again
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Nor_when_the_value_was_changed_and_not_taken_out(bool heard)
    {
        await OpenAsync();
        _note.Values["kicker"] = "Somebody else's";
        await ReadAgainAsync(heard);

        (await AnswerAsync(new { text = "New body" })).ShouldBeFalse();

        _session.Error.ShouldBe(SomeoneChanged);
        _note.Values["text"].ShouldBe("Body");
        _note.Saves.ShouldHaveSingleItem();
    }

    /// <summary>In Arabic the values are shown as their translations: another one is another value.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Nor_over_a_translation_somebody_else_wrote(bool heard)
    {
        await OpenAsync("ar");
        SomebodyRemoves("kicker");
        _note.Arabic["text"] = "نص غيرهم";
        await ReadAgainAsync(heard);

        (await AnswerAsync(new { text = "نص جديد" })).ShouldBeFalse();

        _session.Error.ShouldBe(SomeoneChanged);
        _note.Arabic["text"].ShouldBe("نص غيرهم");
        _note.Saves.ShouldHaveSingleItem();
    }

    /// <summary>The kicker is still held, and shows in the post's own language: its translation going is no removal.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Nor_when_only_the_values_translation_was_taken_out(bool heard)
    {
        await OpenAsync("ar");
        _note.Arabic.Remove("kicker");
        await ReadAgainAsync(heard);

        (await AnswerAsync(new { text = "نص جديد" })).ShouldBeFalse();

        _session.Error.ShouldBe(SomeoneChanged);
        _note.Arabic["text"].ShouldBe("النص");
        _note.Saves.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Nor_over_a_change_that_comes_after_the_studio_read_the_removal()
    {
        await OpenAsync();
        SomebodyRemoves("kicker");
        await ReadAgainAsync();
        _note.Values["text"] = "Somebody else's";

        (await AnswerAsync(new { text = "New body" })).ShouldBeFalse();

        _session.Error.ShouldBe(SomeoneChanged);
        _note.Values["text"].ShouldBe("Somebody else's");
    }

    [Fact]
    public async Task Nor_over_a_change_that_comes_before_the_answer_is_sent_again()
    {
        await OpenAsync();
        SomebodyRemoves("kicker");
        var sent = 0;
        _api.Saving = () =>
        {
            if (++sent == 2) _note.Values["text"] = "Somebody else's";
        };

        (await AnswerAsync(new { text = "New body" })).ShouldBeFalse();

        _session.Error.ShouldBe(SomeoneChanged);
        _note.Values["text"].ShouldBe("Somebody else's");
        _note.Saves.Count.ShouldBe(2);
        _toasts.ShouldBe([SomeoneChanged]);
    }
}

/// <summary>
/// The same dialog opened from the studio's own values form, with something typed in the form first or not: the form loads
/// the post again while it is untouched, and keeps what it loaded once something is typed.
/// </summary>
public sealed class DroppedValueRemovedFormDialogTests : BunitContext
{
    private const string Note = NoteWithDroppedValues.Note;
    private const string SomeoneChanged = "Someone changed this content in Content meanwhile; it is reloaded. Edit it again.";

    private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;
    private readonly IModuleDialogs _dialogs = Substitute.For<IModuleDialogs>();
    private readonly TaskCompletionSource<DialogResult> _answer = new();
    private readonly NoteWithDroppedValues _api = new();
    private StudioSession _session = null!;

    public DroppedValueRemovedFormDialogTests()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("en");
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

    /// <summary>
    /// The dialog answers <paramref name="typed"/>, with <paramref name="style"/> or no style set, after
    /// <paramref name="meanwhile"/> happened to the note.
    /// </summary>
    private async Task EditInTheDialogAsync(string culture, bool typedFirst, bool heard, string typed, Action meanwhile, object? style = null)
    {
        _api.Culture = culture;
        _session = await _api.OpenAsync();
        var form = Render<ContentValuesForm>(p => p.Add(f => f.Session, _session).Add(f => f.ContentId, Note));
        if (typedFirst) form.Find("input[id$='-text']").Input("Typed in the form");

        var editing = form.Find(".cd-pg__wide-button").ClickAsync(new());
        meanwhile();
        if (heard)
        {
            await form.InvokeAsync(() => _session.ReloadPostAsync());
            _session.Error.ShouldBeNull();
            form.Render(p => p.Add(f => f.ContentId, Note)); // Properties renders the form again whenever the session changed
        }
        _answer.SetResult(DialogResult.Ok(new { content = new { text = typed }, style = style ?? new { } }));
        await editing;
    }

    private void SomebodyRemovesTheKicker()
    {
        _api.Values.Remove("kicker");
        _api.Arabic.Remove("kicker"); // Content drops its translations with it
        _api.Revision++;
    }

    [Theory]
    [InlineData("en", false, false, "New body")]
    [InlineData("en", false, true, "New body")]
    [InlineData("en", true, false, "New body")]
    [InlineData("en", true, true, "New body")]
    [InlineData("ar", false, false, "نص جديد")]
    [InlineData("ar", false, true, "نص جديد")]
    [InlineData("ar", true, false, "نص جديد")]
    [InlineData("ar", true, true, "نص جديد")]
    public async Task What_the_dialog_answers_is_saved_without_the_value_somebody_else_removed(string culture, bool typedFirst, bool heard, string typed)
    {
        await EditInTheDialogAsync(culture, typedFirst, heard, typed, SomebodyRemovesTheKicker);

        _session.Error.ShouldBeNull();
        (culture == "ar" ? _api.Arabic : _api.Values)["text"].ShouldBe(typed);
        _api.Values.ContainsKey("kicker").ShouldBeFalse();
    }

    /// <summary>With the kicker goes "bleed", a style Content holds for the note and the note's field no longer has.</summary>
    [Theory]
    [InlineData("en", false, false, "New body")]
    [InlineData("en", true, true, "New body")]
    [InlineData("ar", false, true, "نص جديد")]
    [InlineData("ar", true, false, "نص جديد")]
    public async Task So_is_it_when_they_removed_a_style_the_field_no_longer_has_too(string culture, bool typedFirst, bool heard, string typed)
    {
        _api.Style["bleed"] = "full";

        await EditInTheDialogAsync(culture, typedFirst, heard, typed, () =>
        {
            SomebodyRemovesTheKicker();
            _api.Style.Remove("bleed");
        });

        _session.Error.ShouldBeNull();
        (culture == "ar" ? _api.Arabic : _api.Values)["text"].ShouldBe(typed);
        _api.Values.ContainsKey("kicker").ShouldBeFalse();
        _api.Style.ShouldBeEmpty();
    }

    /// <summary>A field's own dialog may answer with the style it was given.</summary>
    [Fact]
    public async Task So_is_an_answer_that_still_carries_the_style_and_it_does_not_come_back()
    {
        _api.Style["bleed"] = "full";

        await EditInTheDialogAsync("en", false, false, "New body", () =>
        {
            SomebodyRemovesTheKicker();
            _api.Style.Remove("bleed");
        }, new { bleed = "full" });

        _session.Error.ShouldBeNull();
        _api.Values["text"].ShouldBe("New body");
        _api.Style.ShouldBeEmpty();
    }

    /// <summary>An untouched form shows what somebody changed once the post is read again. The dialog still shows what it opened on.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Nothing_is_saved_over_what_somebody_changed_besides(bool typedFirst, bool heard)
    {
        await EditInTheDialogAsync("en", typedFirst, heard, "New body", () =>
        {
            SomebodyRemovesTheKicker();
            _api.Values["text"] = "Somebody else's";
        });

        _session.Error.ShouldBe(SomeoneChanged);
        _api.Values["text"].ShouldBe("Somebody else's");
        _api.Saves.ShouldHaveSingleItem();
    }
}
