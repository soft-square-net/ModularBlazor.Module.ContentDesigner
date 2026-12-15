using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Module.ContentDesigner.WidgetsDesigner.Contracts;
using soft.square.net.Module.ContentDesigner.WidgetsDesigner.Panels;

// The authoring side of Widgets in the Content Designer studio. No pages and no menu entry: the studio mounts its pane and
// editor. The post's public id comes from the Content Designer's hidden API client module.
[assembly: ClientModule(Name = "Widgets designer", Layout = "default",
    Dependencies = new[] { "WebApi.Modules.ContentDesigner.Client" }, Styles = new[] { "designer.css" })]

// The "Widgets" pane (title in i18n/ar.json), right area, post context: a post's widget overrides and the "insert area block"
// button. Shown only to those who hold widgets.place (the permission list is "any one of").
[assembly: DockPanel("widgets", "Widgets", typeof(WidgetsPanel), ForStudio = WidgetsDesignerKeys.Studio,
    ForContext = new[] { WidgetsDesignerKeys.PostContext }, Area = "right", Icon = "layout-panel-left", Order = 65,
    Permissions = new[] { WidgetsDesignerKeys.PlacePermission })]

// The toolbox entry and the Properties editor of the widget-area block.
[assembly: StudioBlockContribution(WidgetsDesignerKeys.Template, "Widget area", typeof(WidgetAreaEditor), Studio = WidgetsDesignerKeys.Studio,
    Icon = "layout-panel-left", Permissions = new[] { WidgetsDesignerKeys.PlacePermission })]
