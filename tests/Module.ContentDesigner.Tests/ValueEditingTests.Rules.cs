using System.Globalization;
using System.Net;
using System.Text.Json;
using soft.square.net.ContentDesigner.Rendering;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// Text the field's value rules keep from being typed (calculated, locked until a condition holds, or hidden): the
/// workspace names it, and the canvas does not offer to edit it in place and says why.
/// </summary>
public partial class ValueEditingTests
{
    private static Api Ruled(string reason, string part = HeadingPart, string key = "text", string label = "Heading") =>
        new() { RuleLocks = [new { part, key, label, reason }] };

    [Theory]
    [InlineData("calculated", "'Heading' is calculated from other values: it cannot be typed.")]
    [InlineData("locked", "'Heading' is locked until its condition is met.")]
    [InlineData("hidden", "'Heading' is hidden by a rule of its field.")]
    public async Task A_text_the_rules_keep_from_being_typed_is_not_edited_in_place(string reason, string message)
    {
        var api = Ruled(reason);
        var session = await Opened(api);

        session.CanEditText(HeadingPart).ShouldBeFalse();
        ValueEditing.Activate(session, HeadingPart).ShouldBe(ActivateKind.Values);
        (await session.EditTextAsync(HeadingPart, "Something else")).ShouldBeFalse();

        api.TextEdits.ShouldBeEmpty();
        TextParts.TextOf(session.Document!, HeadingPart, "text").ShouldBe("Hello");
        _toasts.ShouldHaveSingleItem().ShouldBe(message);
    }

    [Fact]
    public async Task The_canvas_gets_no_text_to_edit_on_it()
    {
        static IEnumerable<PageNode> All(IEnumerable<PageNode> nodes) => nodes.SelectMany(n => n is RegionNode r ? new[] { n }.Concat(All(r.Children)) : [n]);
        async Task<List<string>> Editable(Api api)
        {
            var session = await Opened(api);
            var page = RenderMapping.Page(session.Document!, RenderMapping.Design(session.Views!, session.BlockTemplates), Views.Mobile, session.CanEditText);
            return [.. All(page.Children).Where(n => n.Attributes.ContainsKey("data-has-text")).Select(n => (string)n.Attributes["data-block-id"])];
        }

        (await Editable(new Api())).ShouldBe(["prop:headline", HeadingPart]);
        (await Editable(Ruled("calculated"))).ShouldBe(["prop:headline"]);
        (await Editable(Ruled("locked", "prop:headline", "headline", "Headline"))).ShouldBe([HeadingPart]);
    }

    [Fact]
    public async Task A_rule_on_another_value_of_the_content_leaves_its_text_editable()
    {
        var session = await Opened(Ruled("locked", key: "subtitle", label: "Subtitle"));

        session.CanEditText(HeadingPart).ShouldBeTrue();
    }

    [Fact]
    public async Task A_double_click_says_why_and_opens_the_contents_values()
    {
        var session = await Opened(Ruled("locked"));
        var dialogs = new Dialogs();

        (await session.ActivateAsync(dialogs, HeadingPart)).ShouldBe(ActivateKind.Values);

        _toasts.ShouldHaveSingleItem().ShouldBe("'Heading' is locked until its condition is met.");
        dialogs.Shown.ShouldHaveSingleItem().Parameters.GetProperty("field").GetString().ShouldBe("block.heading");
    }

    [Fact]
    public async Task A_double_click_on_a_calculated_post_value_says_why()
    {
        var session = await Opened(Ruled("calculated", "prop:headline", "headline", "Headline"));
        var dialogs = new Dialogs();

        (await session.ActivateAsync(dialogs, "prop:headline")).ShouldBe(ActivateKind.PostValue);

        dialogs.Shown.ShouldBeEmpty();
        _toasts.ShouldHaveSingleItem().ShouldBe("'Headline' is calculated from other values: it cannot be typed.");
    }

    [Theory]
    [InlineData("calculated", "«العنوان» تُحسب من قيم أخرى: لا يمكن كتابتها.")]
    [InlineData("locked", "«العنوان» مقفلة حتى يتحقق شرطها.")]
    [InlineData("hidden", "«العنوان» مخفية بقاعدة من قواعد حقلها.")]
    public async Task It_says_why_in_Arabic(string reason, string message)
    {
        var (ui, culture) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = new CultureInfo("ar");
            var session = await Opened(Ruled(reason, label: "العنوان"));

            (await session.EditTextAsync(HeadingPart, "شيء آخر")).ShouldBeFalse();

            _toasts.ShouldHaveSingleItem().ShouldBe(message);
        }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, culture); }
    }

    /// <summary>How the studio's pages word a failed call.</summary>
    private sealed class StudioPage : ContentDesignerPageBase
    {
        public static string Words(Exception e) => Describe(e);
    }

    [Fact]
    public async Task A_save_of_values_the_rules_refuse_says_why_and_leaves_the_content_editable()
    {
        const string why = "'Caption' is locked until its condition is met.";
        var api = new Api { ValuesAnswer = HttpStatusCode.BadRequest, ValuesDetail = why };
        var session = await Opened(api, StudioPage.Words);
        var image = ImagePart["content:".Length..];

        (await session.EditContentValuesAsync(image, JsonSerializer.SerializeToElement(new { caption = "Typed over" }),
            ValueEditing.ValuesOf(session.Document, image))).ShouldBeFalse();

        _toasts.ShouldHaveSingleItem().ShouldBe("400: " + why);
        session.CanEditValues(image).ShouldBeTrue(); // not as after Content's 403: the other values are still theirs
    }

    [Fact]
    public async Task It_is_edited_again_once_its_condition_holds()
    {
        var api = Ruled("locked");
        var session = await Opened(api);
        var state = session.TextState;

        api.RuleLocks = null;
        await session.ReloadPostAsync();

        session.CanEditText(HeadingPart).ShouldBeTrue();
        session.TextState.ShouldNotBe(state); // the canvas builds its page again
    }
}
