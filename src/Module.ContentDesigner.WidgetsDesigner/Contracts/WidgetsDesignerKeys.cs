namespace soft.square.net.Module.ContentDesigner.WidgetsDesigner.Contracts;

/// <summary>The names this package shares with the studio and the Widgets module: plain strings, no reference to either.</summary>
public static class WidgetsDesignerKeys
{
    /// <summary>The studio's key (the Content Designer declares the same string).</summary>
    public const string Studio = "contentdesigner";

    /// <summary>The page context the pane is for (a post).</summary>
    public const string PostContext = "content.post";

    /// <summary>The block template id the Content Designer registered in its block catalog.</summary>
    public const string Template = "widget-area";

    /// <summary>Declared by the Widgets module: place the widget-area block and edit a post's overrides. Not implied by widgets.manage or widgets.read.</summary>
    public const string PlacePermission = "widgets.place";

    /// <summary>Declared by the Widgets module: read the tenant's widget list (the pane's switches).</summary>
    public const string ReadPermission = "widgets.read";

    public const string Sidebar = "post.sidebar";
    public const string AfterBody = "post.after-body";

    /// <summary>The only areas a post has.</summary>
    public static readonly IReadOnlyList<string> Areas = [Sidebar, AfterBody];
}
