using System.Net;
using soft.square.net.DynamicFields.Rendering;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// The canvas's code button on rich text a DynamicFields display shows (a block.paragraph through its display, alone or
/// inside a block.body): a rich-text hook that, in the studio's preview only (never on a published page or AMP), wraps a
/// value with markup in the same parts as HtmlBlockView — an icon button, the formatted view, and a read-only view of its
/// sanitized HTML. The display's markup is not Blazor's to patch, so module.js switches between the two on a click of the
/// button (data-cd-html-toggle). Runs last, on what the other hooks made.
/// </summary>
public sealed class StudioHtmlCode : IRichTextProcessor
{
    public static StudioHtmlCode Instance { get; } = new();

    public int Order => int.MaxValue;

    public bool Accepts(RichTextContext context) => context.Preview && !context.Amp && context.Place == RichTextPlace.Body;

    public string Process(string html, RichTextContext context)
    {
        if (!CanvasHtml.HasMarkup(html)) return html;
        var show = WebUtility.HtmlEncode(ModuleTexts.L["Show HTML code"]);
        var hide = WebUtility.HtmlEncode(ModuleTexts.L["Show formatted"]);
        var code = WebUtility.HtmlEncode(ModuleTexts.L["HTML code (read only)"]);
        return $"<div data-cd-html=\"view\">"
            + $"<button type=\"button\" class=\"mud-button-root mud-button-icon cd-html__toggle\" data-cd-html-toggle=\"\" title=\"{show}\" aria-label=\"{show}\" aria-pressed=\"false\" data-show=\"{show}\" data-hide=\"{hide}\">{LucideIcons.Svg("code")}</button>"
            + $"<div class=\"cd-html__view\">{html}</div>"
            + $"<pre class=\"cd-html__code\" dir=\"ltr\" tabindex=\"0\" aria-label=\"{code}\" hidden><code>{WebUtility.HtmlEncode(html)}</code></pre>"
            + "</div>";
    }
}
