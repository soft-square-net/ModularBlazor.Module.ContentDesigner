namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// The Writer screen's rail (studio design v1): the Writer has no dock, so what elsewhere brings a pane forward
/// (a task, a "Fix" link, Ctrl+K) picks a rail tab instead.
/// </summary>
public static class WriterTabs
{
    public const string Write = "write";
    public const string Add = "add";
    public const string Media = "media";
    public const string Ai = "ai";
    public const string Seo = "seo";
    public const string Notes = "notes";

    /// <summary>The tab that stands for a pane (its contribution id or local id); null when the Writer screen has none.</summary>
    public static string? Of(string idOrLocal)
    {
        if (idOrLocal == Seo || idOrLocal.EndsWith(":" + SeoKeys.PanelId, StringComparison.Ordinal)) return Seo;
        return StudioWorkspaces.LocalId(idOrLocal) switch
        {
            WriterPanes.TaskRail or WriterPanes.Checklist or "properties" or "problems" => Write,
            "toolbox" => Add,
            "contents" => Media,
            "assistant" or "ai" => Ai, // Module.Ai's pane is "assistant"
            "activity" or "history" or "workflow" => Notes,
            _ => null
        };
    }
}
