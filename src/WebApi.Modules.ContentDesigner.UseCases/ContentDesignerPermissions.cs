namespace soft.square.net.WebApi.Modules.ContentDesigner.UseCases;

/// <summary>
/// The module's permissions, named <c>&lt;module&gt;.&lt;action&gt;</c>. Declare every permission the module uses (the
/// manifest lists <see cref="All"/>); activation fails on an undeclared one. Admins grant them per tenant.
/// </summary>
public static class ContentDesignerPermissions
{
    public const string Read = "contentdesigner.read";
    public const string Arrange = "contentdesigner.arrange";
    public const string Templates = "contentdesigner.templates";
    public const string Publish = "contentdesigner.publish";

    /// <summary>Add and remove regions and blocks; the Blocks palette; the Structure pane's edits (new studio layout plan, S1).</summary>
    public const string Structure = "contentdesigner.structure";

    /// <summary>Fork, link and re-sync a post's views (the V4 view commands, the All views board).</summary>
    public const string Views = "contentdesigner.views";

    /// <summary>The Outputs (HTML), JSON-LD and Formats panes, and "Save to display draft".</summary>
    public const string Source = "contentdesigner.source";

    /// <summary>Set the tenant's default studio layout per role.</summary>
    public const string LayoutsManage = "contentdesigner.layouts.manage";

    /// <summary>
    /// The permission a caller who holds it keeps the new one (new studio layout plan, S1: nobody loses a command or a
    /// pane). Grants are per user and many are made by shifts, so instead of copying them the check reads the old right
    /// as the new one until the tenant turns <c>ContentDesigner:Studio:ImplyNewPermissions</c> off and grants the new ones.
    /// Null: nothing implies it. <c>structure</c> and <c>views</c> follow <c>arrange</c>; <c>source</c> follows <c>read</c>
    /// (the Outputs pane is open to every reader today); <c>layouts.manage</c> follows the tenant admin's
    /// <c>access.grants.manage</c>.
    /// </summary>
    public static string? ImpliedBy(string permission) => permission switch
    {
        Structure or Views => Arrange,
        Source => Read,
        LayoutsManage => PlatformPermissions.GrantsManage,
        _ => null
    };

    /// <summary>
    /// What a user reads in a refusal for a permission: its name in the request's language (Arabic first), not its id.
    /// Texts the other permissions need are named where they are refused.
    /// </summary>
    public static string DisplayName(string permission) => permission switch
    {
        Structure => Texts.T("Change the structure"),
        Views => Texts.T("Manage the views"),
        Source => Texts.T("See the generated output"),
        LayoutsManage => Texts.T("Manage the studio layouts"),
        _ => permission
    };

    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(Read, "See post designs and templates, run the checks and preview the pages."),
        new(Arrange, "Open a post in the designer, arrange its views and apply templates (on the post's unit, press or category)."),
        new(Templates, "Create, change and delete document and block templates, and choose the default per kind."),
        new(Publish, "Publish and unpublish a post's design (on the post's unit, press or category)."),
        new(Structure, "Add and remove regions and blocks in a post's design: the Blocks palette and the Structure pane's edits."),
        new(Views, "Fork, link and re-sync a post's views (Own copy, Linked, re-sync with the base)."),
        new(Source, "See a post's generated output: the HTML and AMP pages, JSON-LD and the formats."),
        new(LayoutsManage, "Set the tenant's default studio layout for each role.")
    ];
}
