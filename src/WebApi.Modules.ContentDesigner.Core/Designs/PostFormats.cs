using soft.square.net.WebApi.Modules.ContentDesigner.Core;
namespace soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;

/// <summary>
/// The Personalized Formatter's formats, as this module names them. A <b>format</b> is a DynamicFields page display of
/// the post's kind: <c>full</c> is the Standard format and every other one is keyed <c>full-…</c> (DynamicFields'
/// <c>StarterFormats</c>; the same keys, kept here because modules share no types). A design that names a format
/// (<see cref="DesignViews.Format"/>) is published as the post rendered through that display instead of its own
/// arrangement.
/// </summary>
public static class PostFormats
{
    public const string Standard = "full";
    public const string Prefix = "full-";
    public const string Visual = "full-visual";
    public const string Skim = "full-skim";
    public const string LongRead = "full-long-read";
    public const string Listen = "full-listen";

    /// <summary>The starter library's formats, Standard first.</summary>
    public static IReadOnlyList<string> Starters { get; } = [Standard, Visual, Skim, LongRead, Listen];

    /// <summary>Whether a display key is a format's: <c>full</c> or <c>full-…</c>, and a display key at all.</summary>
    public static bool IsFormat(string? key) =>
        DisplayKeys.IsKey(key) && (key == Standard || (key!.StartsWith(Prefix, StringComparison.Ordinal) && key.Length > Prefix.Length));

    /// <summary>The format a design names, checked: null (its own arrangement) or a format key.</summary>
    public static string? Checked(string? format)
    {
        if (string.IsNullOrWhiteSpace(format)) return null;
        var key = format.Trim();
        if (!IsFormat(key))
            throw new DomainException(Texts.T("'{0}' is not a format: a format is a page display, keyed full or full-… (such as full-visual).", format));
        return key;
    }
}
