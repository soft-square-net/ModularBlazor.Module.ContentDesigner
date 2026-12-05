using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Transfer;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Packs;

/// <summary>
/// ContentDesigner's part of a configuration pack (<c>contentdesigner.pack-part</c> v1): document templates, each a
/// <see cref="DesignFile"/> of type template, and block templates. Nothing in it is a database id; the fields and
/// displays they use travel in DynamicFields' part, named in the part's <c>requires</c>.
/// </summary>
public sealed record DesignPackContent(string? Format, int FormatVersion, IReadOnlyList<PackedTemplate>? Templates = null,
    IReadOnlyList<DesignFileBlockTemplate>? BlockTemplates = null)
{
    public const string FormatName = "contentdesigner.pack-part";
    public const int CurrentVersion = 1;

    /// <summary>The most templates, and the most block templates, in one pack.</summary>
    public const int MaxItems = 200;

    public const string TemplateType = "contentdesigner.template";
    public const string BlockTemplateType = "contentdesigner.block-template";
    public const string PartType = "contentdesigner.part";
}

/// <summary>
/// One document template. <see cref="IsDefault"/>: it was its kind's default; here it becomes the default only when the
/// kind has none.
/// </summary>
public sealed record PackedTemplate(DesignFile Design, bool IsDefault = false);
