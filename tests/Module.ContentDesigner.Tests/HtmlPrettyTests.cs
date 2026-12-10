using System.Text.Json;
using soft.square.net.Module.ContentDesigner.Studio;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>The indented display of the output HTML and AMP pages (display only: the published page is not touched).</summary>
public class HtmlPrettyTests
{
    private const string Page =
        "<!doctype html><html lang=\"ar\" dir=\"rtl\"><head><meta charset=\"utf-8\"><title>A &amp; B</title>"
        + "<script type=\"application/ld+json\">{\"@context\":\"https://schema.org\",\"headline\":\"x\\u003cy\",\"n\":[1,2.50]}</script>"
        + "<style>a{color:red}.b{margin:0}</style></head><body><h1>Title</h1><p>Hello <b>big</b> world</p>"
        + "<pre>  keep\n    this </pre><ul><li>one</li><li>two</li></ul><img src=\"a.png\" alt=\"q > r\"></body></html>";

    [Fact]
    public void Breaks_lines_and_indents()
    {
        var text = HtmlPretty.Format(Page);
        var lines = text.Split('\n');
        Assert.Contains("<html lang=\"ar\" dir=\"rtl\">", lines);
        Assert.Contains("  <head>", lines);
        Assert.Contains("    <meta charset=\"utf-8\">", lines);
        Assert.Contains("    <title>A &amp; B</title>", lines);
        Assert.Contains("    <h1>Title</h1>", lines);
        Assert.Contains("      <li>one</li>", lines);
        Assert.Contains("    <p>", lines);
        Assert.Contains("      Hello <b>big</b> world", lines);
        Assert.Contains("    <img src=\"a.png\" alt=\"q > r\">", lines);
    }

    [Fact]
    public void Pretty_prints_json_ld_and_keeps_it_script_safe()
    {
        var text = HtmlPretty.Format(Page);
        Assert.Contains("        \"@context\": \"https://schema.org\",", text.Split('\n'));
        Assert.Contains("\"headline\": \"x\\u003cy\"", text);
        Assert.Contains("2.50", text);
        var start = text.IndexOf("ld+json\">\n", StringComparison.Ordinal) + "ld+json\">\n".Length;
        var json = text[start..text.IndexOf("</script>", start, StringComparison.Ordinal)];
        using var parsed = JsonDocument.Parse(json);
        Assert.Equal("x<y", parsed.RootElement.GetProperty("headline").GetString());
    }

    [Fact]
    public void Leaves_invalid_json_ld_unchanged()
    {
        var text = HtmlPretty.Format("<script type=\"application/ld+json\">{\"a\": oops,}</script>");
        Assert.Contains("{\"a\": oops,}", text);
    }

    [Fact]
    public void Keeps_style_and_pre_contents_as_written()
    {
        var text = HtmlPretty.Format(Page);
        Assert.Contains("a{color:red}.b{margin:0}", text);
        Assert.Contains("<pre>  keep\n    this </pre>", text);
    }

    [Fact]
    public void Keeps_ordinary_scripts_as_written()
    {
        var text = HtmlPretty.Format("<body><script>if(a<b){x()}</script></body>");
        Assert.Contains("if(a<b){x()}", text);
    }

    [Fact]
    public void Is_stable_when_formatted_again()
    {
        var once = HtmlPretty.Format(Page);
        Assert.Equal(once, HtmlPretty.Format(once));
    }

    [Fact]
    public void Only_whitespace_changes_outside_json_ld()
    {
        static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));
        var page = "<!doctype html><html><head><title>T</title><style>a{b:c}</style></head><body><div><p>Some <i>text</i> here</p><br><span>x</span></div></body></html>";
        Assert.Equal(Squash(page), Squash(HtmlPretty.Format(page)));
    }

    [Fact]
    public void Handles_amp_pages_and_empty_input()
    {
        var amp = HtmlPretty.Format("<!doctype html><html amp><head><script async src=\"https://cdn.ampproject.org/v0.js\"></script><style amp-custom>p{x:y}</style></head><body><amp-img src=\"a\" width=\"1\" height=\"1\"></amp-img></body></html>");
        Assert.Contains("<script async src=\"https://cdn.ampproject.org/v0.js\"></script>", amp);
        Assert.Contains("p{x:y}", amp);
        Assert.Equal("", HtmlPretty.Format(""));
    }

    [Fact]
    public void Pretty_json_ld_of_non_json_is_returned_as_given() => Assert.Equal("nope", HtmlPretty.PrettyJsonLd("nope"));
}
