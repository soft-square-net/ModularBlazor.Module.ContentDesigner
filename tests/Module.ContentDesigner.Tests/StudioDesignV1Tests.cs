using Bunit;
using soft.square.net.Module.ContentDesigner.Panels;
using soft.square.net.Module.ContentDesigner.Studio;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>Studio design v1: the visible Writer / Designer switch, and «كل العروض» in Properties.</summary>
public sealed class StudioDesignV1Tests : BunitContext
{
    private const string Paragraph = "content:p1";

    /// <summary>Mobile has its own design, Tablet and Desktop follow it, AMP has its own copy.</summary>
    private static DViews Sample()
    {
        var mobile = new DView([new DRegion("body", "Section")], [new DPlacement(Paragraph, "body", 0)]);
        return new DViews(mobile, DView.Inherit(Views.Mobile), DView.Inherit(Views.Tablet), mobile);
    }

    [Fact]
    public void A_change_in_every_view_reaches_each_own_design_and_forks_no_linked_view()
    {
        var views = DesignEditor.InEveryView(Sample(), Paragraph, (v, view) => DesignEditor.SetHidden(v, view, Paragraph, true));

        foreach (var view in Views.All)
            DesignEditor.FindPlacement(DesignEditor.Resolve(views, view), Paragraph)!.Hidden.ShouldBeTrue();
        views.Tablet.LinkedTo.ShouldBe(Views.Mobile);
        views.Desktop.LinkedTo.ShouldBe(Views.Tablet);
    }

    [Fact]
    public void A_view_without_the_part_is_left_as_it_is()
    {
        var sample = Sample();
        var views = sample.With(Views.Amp, new DView([new DRegion("body", "Section")], []));

        var changed = DesignEditor.InEveryView(views, Paragraph, (v, view) => DesignEditor.SetSpan(v, view, Paragraph, "6"));

        changed[Views.Amp].ShouldBeSameAs(views[Views.Amp]);
        DesignEditor.FindPlacement(changed.Mobile, Paragraph)!.Span.ShouldBe("6");
    }

    [Fact]
    public void The_switch_goes_to_the_writer_and_back_to_the_design_workspace()
    {
        var picked = new List<string>();
        var cut = Render<WorkspaceSwitch>(p => p
            .Add(s => s.Workspace, StudioWorkspaces.Designer)
            .Add(s => s.Workspaces, [StudioWorkspaces.Designer, StudioWorkspaces.Editor, StudioWorkspaces.Writer])
            .Add(s => s.DesignWorkspace, StudioWorkspaces.Designer)
            .Add(s => s.OnWorkspace, w => picked.Add(w)));

        cut.Find("[data-layout=designer]").GetAttribute("aria-pressed").ShouldBe("true");
        cut.Find("[data-layout=designer]").Click(); // already there
        cut.Find("[data-layout=writer]").Click();
        picked.ShouldBe([StudioWorkspaces.Writer]);

        cut.Render(p => p.Add(s => s.Workspace, StudioWorkspaces.Writer));
        cut.Find("[data-layout=writer]").GetAttribute("aria-pressed").ShouldBe("true");
        cut.Find("[data-layout=designer]").Click();
        picked.ShouldBe([StudioWorkspaces.Writer, StudioWorkspaces.Designer]);
    }

    [Fact]
    public void A_user_with_only_the_writer_workspace_sees_no_switch()
    {
        var cut = Render<WorkspaceSwitch>(p => p
            .Add(s => s.Workspace, StudioWorkspaces.Writer)
            .Add(s => s.Workspaces, [StudioWorkspaces.Writer])
            .Add(s => s.DesignWorkspace, StudioWorkspaces.Writer));

        cut.FindAll("[data-layout-switch]").ShouldBeEmpty();
    }
}
