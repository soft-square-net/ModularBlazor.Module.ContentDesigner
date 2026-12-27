using soft.square.net.Module.ContentDesigner.Panels;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Module.ContentDesigner.Studio;

// The studio's own panes, declared like any other module's (the dock-panel contract): the studio lists every panel for
// "contentdesigner" (IStudioPanels) and mounts each through the host's mb-module-panel root component, so its own and
// other modules' panels (a workflow status, an Elsa Studio pane) are arranged, saved and restored the same way.
// The Designer panel holds a dock of its own (StudioKeys.Designer): the canvas in the middle, Properties docked at the
// start and Toolbox auto-hidden on the end strip; each can be pinned open or auto-hidden like the studio's outer panes.
[assembly: DockPanel("designer", "Designer", typeof(DesignerPanel), ForStudio = StudioKeys.Studio, ForContext = new[] { StudioKeys.Post },
    Document = true, Icon = "layout-template", Order = 10)]
[assembly: DockPanel("output", "Output", typeof(OutputPanel), ForStudio = StudioKeys.Studio, ForContext = new[] { StudioKeys.Post },
    Document = true, Icon = "file-code-2", Order = 20, Permissions = new[] { "contentdesigner.source", "contentdesigner.read" })]
// The Templates pane «القوالب» (template library L3): on the dock's start side, first in its group. The dock mirrors in
// right-to-left, so "left" is the start: the pane sits on the right in Arabic. A saved layout without it gets it added
// (DockLayouts.AddMissing), without a new layout key.
[assembly: DockPanel("templates", "Templates", typeof(TemplateLibraryPanel), ForStudio = StudioKeys.Studio, ForContext = new[] { StudioKeys.Post },
    Area = "left", Icon = "library", Order = 0)]
[assembly: DockPanel("contents", "Contents", typeof(ContentsPanel), ForStudio = StudioKeys.Studio, ForContext = new[] { StudioKeys.Post },
    Area = "left", Icon = "layers", Order = 10)]
[assembly: DockPanel("structure", "Structure", typeof(StructurePanel), ForStudio = StudioKeys.Studio, ForContext = new[] { StudioKeys.Post },
    Area = "left", Icon = "list-tree", Order = 20)]
[assembly: DockPanel("explorer", "Explorer", typeof(ExplorerPanel), ForStudio = StudioKeys.Studio, ForContext = new[] { StudioKeys.Post },
    Area = "left", Icon = "folder-tree", Order = 40)]
[assembly: DockPanel("workflow", "Workflow", typeof(WorkflowPanel), ForStudio = StudioKeys.Studio, ForContext = new[] { StudioKeys.Post },
    Area = "right", Icon = "workflow", Order = 20)]
[assembly: DockPanel("formats", "Formats", typeof(FormatsPanel), ForStudio = StudioKeys.Studio, ForContext = new[] { StudioKeys.Post },
    Area = "right", Icon = "paintbrush", Order = 25, Permissions = new[] { "contentdesigner.source", "contentdesigner.read" })]
[assembly: DockPanel("history", "History", typeof(HistoryPanel), ForStudio = StudioKeys.Studio, ForContext = new[] { StudioKeys.Post },
    Area = "right", Icon = "history", Order = 28)]
[assembly: DockPanel("jsonld", "JSON-LD", typeof(JsonLdPanel), ForStudio = StudioKeys.Studio, ForContext = new[] { StudioKeys.Post },
    Area = "right", Icon = "braces", Order = 30, Permissions = new[] { "contentdesigner.source", "contentdesigner.read" })]
[assembly: DockPanel("postjson", "Post JSON", typeof(PostJsonPanel), ForStudio = StudioKeys.Studio, ForContext = new[] { StudioKeys.Post },
    Area = "right", Icon = "braces", Order = 32, Permissions = new[] { "contentdesigner.source", "contentdesigner.read" })]
[assembly: DockPanel("problems", "Problems", typeof(ProblemsPanel), ForStudio = StudioKeys.Studio, ForContext = new[] { StudioKeys.Post },
    Area = "bottom", Icon = "circle-alert", Order = 10)]
[assembly: DockPanel("activity", "Activity", typeof(ActivityPanel), ForStudio = StudioKeys.Studio, ForContext = new[] { StudioKeys.Post },
    Area = "bottom", Icon = "activity", Order = 20)]

// The Output, Formats and JSON-LD panes need contentdesigner.source (new studio layout plan, S1). The shell only knows the
// permission by name, not what implies it (contentdesigner.read does while ContentDesigner:Studio:ImplyNewPermissions is
// on), so each lists "read" too and stays on offer to every reader; the pane itself says "no right" when the post's rights
// do not give source (StudioSession.CanSource), and the server refuses the calls.

// Inside the Designer panel.
[assembly: DockPanel("canvas", "Canvas", typeof(CanvasPanel), ForStudio = StudioKeys.Designer, ForContext = new[] { StudioKeys.Post },
    Document = true, Icon = "layout-template", Order = 10)]
[assembly: DockPanel("properties", "Properties", typeof(PropertiesPanel), ForStudio = StudioKeys.Designer, ForContext = new[] { StudioKeys.Post },
    Area = "left", Icon = "sliders-horizontal", Order = 10)]
[assembly: DockPanel("toolbox", "Toolbox", typeof(ToolboxPanel), ForStudio = StudioKeys.Designer, ForContext = new[] { StudioKeys.Post },
    Area = "right", Icon = "shapes", Order = 10)]

// The panes only the new studio offers (new studio layout plan, S5): they are on their own studio key (StudioKeys.StudioNew), so
// the classic route's dock is unchanged. All views is a document tab and needs contentdesigner.views (arrange implies it, and
// the shell cannot see implication, so it lists arrange too); the Layout manager needs contentdesigner.layouts.manage
// (a tenant admin holds it through access.grants.manage), and is offered to the Admin workspace only.
[assembly: DockPanel("allviews", "All views", typeof(AllViewsPanel), ForStudio = StudioKeys.StudioNew, ForContext = new[] { StudioKeys.Post },
    Document = true, Icon = "layout-grid", Order = 15, Permissions = new[] { "contentdesigner.views", "contentdesigner.arrange" })]
[assembly: DockPanel("layouts", "Layout manager", typeof(LayoutManagerPanel), ForStudio = StudioKeys.StudioNew, ForContext = new[] { StudioKeys.Post },
    Area = "right", Icon = "layout-dashboard", Order = 35, Permissions = new[] { "contentdesigner.layouts.manage", "access.grants.manage" })]
// The Writer workspace's own panes (Studio layout plan, S4), listed under their own key so the classic studio does not offer them.
[assembly: DockPanel("taskrail", "Tasks", typeof(WriterTaskRailPanel), ForStudio = StudioKeys.Writer, ForContext = new[] { StudioKeys.Post },
    Area = "left", Icon = "list-checks", Order = 0)]
[assembly: DockPanel("checklist", "Ready to send", typeof(WriterChecklistPanel), ForStudio = StudioKeys.Writer, ForContext = new[] { StudioKeys.Post },
    Area = "right", Icon = "circle-check", Order = 0)]
