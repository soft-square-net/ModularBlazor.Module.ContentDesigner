namespace soft.square.net.ContentDesigner.Rendering;

/// <summary>The words a post list block writes itself, in the page's language: Arabic, else English.</summary>
public static class PostListText
{
    /// <summary>The block's field key.</summary>
    public const string FieldKey = "block.posts";

    private static bool Arabic(string culture) => culture.Split('-')[0].Equals("ar", StringComparison.OrdinalIgnoreCase);

    /// <summary>The name of a list without a heading, for assistive technology.</summary>
    public static string Label(string culture) => Arabic(culture) ? "منشورات" : "Posts";

    /// <summary>What a block lists, where its posts are not read (the studio's canvas).</summary>
    public static string Describe(string culture, string? source, string display) => Arabic(culture)
        ? $"قائمة منشورات: {source switch { "section" => "من قسم", "tag" => "بوسم", "post" => "منشور واحد", _ => "الأحدث" }}، بعرض {display}"
        : $"Post list: {source switch { "section" => "of a section", "tag" => "of a tag", "post" => "one post", _ => "latest" }}, shown as {display}";

    /// <summary>The list display a block asks for: its value when it is a display key, else <c>card</c>.</summary>
    public static string DisplayOf(string? value) =>
        value is { Length: > 0 and <= 64 } && value.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-') ? value : "card";
}
