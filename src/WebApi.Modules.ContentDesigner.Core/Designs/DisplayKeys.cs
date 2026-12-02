using System.Text.RegularExpressions;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;

/// <summary>DynamicFields' display keys, as a placement names them (the same rule DynamicFields checks).</summary>
public static partial class DisplayKeys
{
    public const int MaxLength = 64;

    /// <summary>The display a block shows through when its placement names none.</summary>
    public const string Default = "default";

    [GeneratedRegex("^[a-z][a-z0-9]*(?:-[a-z0-9]+)*$")]
    private static partial Regex Pattern();

    /// <summary>Lowercase words joined by '-': <c>default</c>, <c>card</c>, <c>list-item</c>.</summary>
    public static bool IsKey(string? key) => key is { Length: > 0 and <= MaxLength } && Pattern().IsMatch(key);
}
