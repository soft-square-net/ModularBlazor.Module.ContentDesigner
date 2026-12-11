namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>The commands of the Writer's floating format bar.</summary>
public enum FormatCommand { Bold, Italic, Link, Heading2, Heading3, List }

/// <summary>One button of the format bar: what it is, and whether (and why not) it may be used now.</summary>
public sealed record FormatButton(FormatCommand Command, string Icon, string Label, bool Enabled, string? Why);

/// <summary>
/// What the floating format bar offers over selected text (Studio layout plan, S4). The levels are Content's own rich text
/// rights (<see cref="StudioSession.RichTextOf"/>): <c>full</c> allows every command, <c>basic</c> only bold and italic
/// (words, bold, italic, underline), <c>none</c> nothing. A post that may not be changed now allows nothing. Pure, so the rules are
/// tested without a browser; the bar's buttons open the content's rich text editor (the platform's, the existing path), which
/// applies them.
/// </summary>
public static class WriterFormat
{
    private static readonly (FormatCommand Command, string Icon, bool Basic)[] All =
    [
        (FormatCommand.Bold, "bold", true),
        (FormatCommand.Italic, "italic", true),
        (FormatCommand.Link, "link", false),
        (FormatCommand.Heading2, "heading", false),
        (FormatCommand.Heading3, "heading", false),
        (FormatCommand.List, "list", false),
    ];

    public static string Label(FormatCommand command) => command switch
    {
        FormatCommand.Bold => L["Bold"].Value,
        FormatCommand.Italic => L["Italic"].Value,
        FormatCommand.Link => L["Link"].Value,
        FormatCommand.Heading2 => L["Heading"].Value,
        FormatCommand.Heading3 => L["Subheading"].Value,
        _ => L["List"].Value
    };

    /// <summary>The name the canvas page's formatBar.apply knows the command by; null for the ones it does not apply (a link asks for an address).</summary>
    public static string? InPlaceName(FormatCommand command) => command switch
    {
        FormatCommand.Bold => "bold",
        FormatCommand.Italic => "italic",
        FormatCommand.Heading2 => "h2",
        FormatCommand.Heading3 => "h3",
        FormatCommand.List => "list",
        _ => null
    };

    public static IReadOnlyList<FormatButton> Buttons(string richTextLevel, bool postLocked)
    {
        string? Why(bool basic) =>
            postLocked ? L["The post is read only now: you may not change it."].Value
            : richTextLevel == "none" ? L["You may not change rich text here."].Value
            : richTextLevel == "full" || basic ? null
            : L["Your rich text right covers words, bold and italic only."].Value;
        return [.. All.Select(a => new FormatButton(a.Command, a.Icon, Label(a.Command), Why(a.Basic) is null, Why(a.Basic)))];
    }
}
