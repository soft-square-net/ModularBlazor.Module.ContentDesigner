namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// One command of the new studio's toolbar. The toolbar draws them by group and Ctrl+K searches the same list, so a command
/// is defined once. <see cref="Why"/> is the reason it cannot run now (it shows in the tooltip, and the button is off); a
/// command the user may not have at all is not in the list. <see cref="Labeled"/> commands show their name beside the icon
/// when there is room (the others are icons with tooltips); <see cref="OnToolbar"/> false keeps one in Ctrl+K only.
/// </summary>
public sealed record StudioCommand(string Id, string Group, string Icon, string Label, Func<Task> Run, string? Shortcut = null, string? Why = null,
    string? Keywords = null, bool Pressed = false, bool Dot = false, bool Primary = false, bool Labeled = false, bool OnToolbar = true)
{
    public bool Enabled => Why is null;

    /// <summary>"Name (shortcut): why it is off", the pattern of every toolbar tooltip.</summary>
    public string Tip => Tooltip(Shortcut is null ? Label : $"{Label} ({Shortcut})", Why);

    public static string Tooltip(string name, string? why) => string.IsNullOrWhiteSpace(why) ? name : $"{name}: {why}";

    public SearchItem ToSearchItem(string groupLabel) => new(Id, Label, groupLabel, Icon, Shortcut, Keywords, Why);
}
