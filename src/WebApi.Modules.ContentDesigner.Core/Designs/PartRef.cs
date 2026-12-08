using soft.square.net.WebApi.Modules.ContentDesigner.Core;
namespace soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;

public enum PartKind
{
    /// <summary>A root value of the post (<c>prop:headline</c>).</summary>
    Prop,
    /// <summary>One content attached to the post (<c>content:{id}</c>).</summary>
    Content,
    /// <summary>
    /// The post's body (<c>body</c>): its body tree (a <c>block.body</c> and what it holds) and the post's other contents
    /// no placement names, in reading order. Designs saved before Displays D2 name it <c>items</c>, read as the body.
    /// </summary>
    Body,
    /// <summary>
    /// A block the design holds itself (<c>block:{id}</c>): a template of the studio's catalog and its data, kept in the
    /// placement (<see cref="Placement.Block"/>), not a value of the post.
    /// </summary>
    Block
}

/// <summary>What a placement shows: <c>prop:{key}</c>, <c>content:{id}</c> or <c>body</c> (formerly <c>items</c>).</summary>
public readonly record struct PartRef(PartKind Kind, string Key)
{
    public const string BodyText = "body";

    /// <summary>The body part's name before Displays D2; still read, written as <see cref="BodyText"/>.</summary>
    public const string LegacyItemsText = "items";

    public const int MaxKeyLength = 100;

    public static PartRef Body { get; } = new(PartKind.Body, "");

    public static PartRef Prop(string key) => new(PartKind.Prop, key);

    public static PartRef Content(string id) => new(PartKind.Content, id);

    public static PartRef Block(string id) => new(PartKind.Block, id);

    /// <summary>Whether the text names the body part (<c>body</c>, or the legacy <c>items</c>).</summary>
    public static bool IsBody(string? text) => text is BodyText or LegacyItemsText;

    public static bool TryParse(string? text, out PartRef part)
    {
        part = default;
        if (text is null) return false;
        if (IsBody(text)) { part = Body; return true; }
        var colon = text.IndexOf(':');
        if (colon <= 0) return false;
        var key = text[(colon + 1)..];
        if (key.Length is 0 or > MaxKeyLength || key.Trim() != key) return false;
        switch (text[..colon])
        {
            case "prop": part = Prop(key); return true;
            case "content": part = Content(key); return true;
            case "block": part = Block(key); return true;
            default: return false;
        }
    }

    public static PartRef Parse(string text) =>
        TryParse(text, out var part) ? part : throw new DomainException(Texts.T("'{0}' is not a part (prop:{{key}}, content:{{id}}, block:{{id}} or body).", text));

    public override string ToString() => Kind switch
    {
        PartKind.Body => BodyText,
        PartKind.Prop => "prop:" + Key,
        PartKind.Block => "block:" + Key,
        _ => "content:" + Key
    };
}
