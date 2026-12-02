namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>Bold, italic and link on selected words of a rich text value (SEO rollout wave 7a): the value's HTML, edited.</summary>
public class RichTextFormatTests
{
    private static string Apply(string html, string selected, TextFormat format, string? href = null, int? start = null)
    {
        var at = start ?? RichTextFormat.TextOf(html).IndexOf(selected, StringComparison.Ordinal);
        return RichTextFormat.Apply(html, at, at + selected.Length, selected, format, href);
    }

    [Fact]
    public void Bold_wraps_the_selected_words()
    {
        Apply("<p>Hello big world</p>", "big", TextFormat.Bold).ShouldBe("<p>Hello <strong>big</strong> world</p>");
        Apply("<p>Hello big world</p>", "big", TextFormat.Italic).ShouldBe("<p>Hello <em>big</em> world</p>");
    }

    [Fact]
    public void A_format_every_selected_word_has_is_taken_off()
    {
        Apply("<p>Hello <strong>big</strong> world</p>", "big", TextFormat.Bold).ShouldBe("<p>Hello big world</p>");
        Apply("<p>Hello <b>big</b> world</p>", "big", TextFormat.Bold).ShouldBe("<p>Hello big world</p>");
        // Part bold, part not: the whole selection becomes bold.
        Apply("<p>Hello <strong>big</strong> world</p>", "big world", TextFormat.Bold).ShouldBe("<p>Hello <strong>big world</strong></p>");
        // Taking it off part of a bold run leaves the rest bold.
        Apply("<p><strong>Hello big</strong></p>", "big", TextFormat.Bold).ShouldBe("<p><strong>Hello </strong>big</p>");
    }

    [Fact]
    public void Across_paragraphs_each_stays_well_formed()
    {
        Apply("<p>One two</p><p>three four</p>", "two" + "three", TextFormat.Italic)
            .ShouldBe("<p>One <em>two</em></p><p><em>three</em> four</p>");
    }

    [Fact]
    public void Marks_nest_and_other_inline_elements_are_kept()
    {
        var italic = Apply("<p>Hello <strong>big</strong> world</p>", "big", TextFormat.Italic);
        italic.ShouldBe("<p>Hello <strong><em>big</em></strong> world</p>");
        Apply("<p>a <mark>b c</mark> d</p>", "c", TextFormat.Bold).ShouldBe("<p>a <mark>b <strong>c</strong></mark> d</p>");
        Apply("<p>a<br>b c</p>", "c", TextFormat.Bold).ShouldBe("<p>a<br>b <strong>c</strong></p>");
    }

    [Fact]
    public void A_link_goes_outermost_and_is_taken_off_with_no_address()
    {
        var linked = Apply("<p>Read the <em>full</em> story</p>", "full story", TextFormat.Link, "https://example.com/a?b=1&c=2");
        linked.ShouldBe("<p>Read the <a href=\"https://example.com/a?b=1&amp;c=2\"><em>full</em> story</a></p>");

        Apply(linked, "full story", TextFormat.Link, null).ShouldBe("<p>Read the <em>full</em> story</p>");
        Apply("<p>a b</p>", "b", TextFormat.Link, "/news/1").ShouldBe("<p>a <a href=\"/news/1\">b</a></p>");
    }

    [Fact]
    public void Only_safe_link_addresses_are_taken()
    {
        Should.Throw<EditException>(() => Apply("<p>a b</p>", "b", TextFormat.Link, "javascript:alert(1)"));
        Should.Throw<EditException>(() => Apply("<p>a b</p>", "b", TextFormat.Link, "https://x\" onclick=\"y"));
        RichTextFormat.IsLink("mailto:desk@example.com").ShouldBeTrue();
    }

    [Fact]
    public void Arabic_and_entities_are_written_as_text()
    {
        Apply("<p>مرحبا بالعالم &amp; أهلا</p>", "بالعالم", TextFormat.Bold).ShouldBe("<p>مرحبا <strong>بالعالم</strong> &amp; أهلا</p>");
        RichTextFormat.TextOf("<p>a &lt; b</p>").ShouldBe("a < b");
    }

    [Fact]
    public void A_range_that_does_not_hold_the_words_falls_back_to_their_one_place()
    {
        RichTextFormat.Apply("<p>Hello big world</p>", 0, 3, "big", TextFormat.Bold).ShouldBe("<p>Hello <strong>big</strong> world</p>");
        Should.Throw<EditException>(() => RichTextFormat.Apply("<p>big and big</p>", 1, 4, "big", TextFormat.Bold)); // twice: which one?
        Should.Throw<EditException>(() => RichTextFormat.Apply("<p>Hello</p>", 0, 3, "xyz", TextFormat.Bold));
        Should.Throw<EditException>(() => RichTextFormat.Apply("<p>Hello</p>", 0, 0, "", TextFormat.Bold));
    }

    [Fact]
    public void Has_says_whether_every_selected_word_has_the_format()
    {
        RichTextFormat.Has("<p>a <strong>b c</strong></p>", 2, 5, "b c", TextFormat.Bold).ShouldBeTrue();
        RichTextFormat.Has("<p>a <strong>b</strong> c</p>", 2, 5, "b c", TextFormat.Bold).ShouldBeFalse();
    }
}
