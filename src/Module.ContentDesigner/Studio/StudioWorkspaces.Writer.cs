namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>The local dock ids of the Writer workspace's own panes.</summary>
public static class WriterPanes
{
    public const string TaskRail = "taskrail";
    public const string Checklist = "checklist";
}

public static partial class StudioWorkspaces
{
    /// <summary>
    /// The Writer's Focus canvas (Studio layout plan, S4): the canvas in focus, the task rail on the start side with the
    /// post's contents, the "Ready to send" checklist (the Problems simplified) at the end with the panes a writer uses (Properties for
    /// content, AI, SEO), Activity below, and History and Workflow folded into the side strip. No Structure, Blocks palette,
    /// Output, JSON-LD, Formats, Templates or full Problems pane: the writer adds blocks inline on the canvas.
    /// </summary>
    private static readonly Spec WriterSpec = new(
        Left: [WriterPanes.TaskRail, "contents"],
        Documents: ["canvas"],
        Bottom: ["activity"],
        Right: [WriterPanes.Checklist, "properties", "ai", SeoPane],
        StripLeft: [],
        StripRight: ["history", "workflow"]);
}
