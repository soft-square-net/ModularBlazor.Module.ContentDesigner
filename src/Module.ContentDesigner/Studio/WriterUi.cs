using soft.square.net.Module.ContentDesigner.Panels;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>Words, icons and jumps shared by the Writer workspace's task rail, checklist and summary.</summary>
public static class WriterUi
{
    public static string Label(string taskId) => taskId switch
    {
        WriterTasks.Headline => L["Headline and summary"].Value,
        WriterTasks.Body => L["Body"].Value,
        WriterTasks.Media => L["Media"].Value,
        WriterTasks.Seo => L["SEO basics"].Value,
        WriterTasks.Ready => L["Ready to send"].Value,
        _ => taskId
    };

    public static string StateLabel(WriterTaskState state) => state switch
    {
        WriterTaskState.Done => L["Done"].Value,
        WriterTaskState.Attention => L["Needs attention"].Value,
        WriterTaskState.Optional => L["Optional"].Value,
        _ => L["To do"].Value
    };

    public static string StateIcon(WriterTaskState state) => state switch
    {
        WriterTaskState.Done => "check",
        WriterTaskState.Attention => "triangle-alert",
        _ => "circle"
    };

    /// <summary>The pane the Writer's "SEO" and "ready" steps show instead of a part.</summary>
    public static string PaneOf(WriterTask task) => task.Pane ?? WriterPanes.Checklist;

    /// <summary>A click on a step: selects its part on the canvas (in its view), or shows its pane.</summary>
    public static Task GoAsync(StudioSession session, WriterTask task)
    {
        if (task.Part is { } part)
        {
            session.Select(part);
            return Task.CompletedTask;
        }
        return DesignerPanel.RequestShowAsync(PaneOf(task));
    }

    /// <summary>A "Fix" link: selects what the problem is about, in its view.</summary>
    public static void Fix(StudioSession session, ProblemTarget target)
    {
        if (target.View is { } view) session.SelectView(view);
        session.Select(target.Id);
    }

    /// <summary>The tasks as the session stands now.</summary>
    public static IReadOnlyList<WriterTask> TasksOf(StudioSession session) =>
        WriterTasks.Build(session.Document, session.Views, session.Problems, session.Report is not null, session.ReportStale,
            [.. (session.Workspace?.KindValues ?? []).Where(v => v.Required && v.Kind.EndsWith("Text", StringComparison.Ordinal)).Select(v => v.Key)]);

    public static WriterChecklist ChecklistOf(StudioSession session) =>
        WriterChecklist.Build(session.Problems, session.Views, session.Document, session.Report is not null, session.ReportStale);
}
