using Shouldly;
using soft.square.net.Module.ContentDesigner.Studio;
using Xunit;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>The Writer screen of studio design v1: its rail stands for the panes the Writer's dock had.</summary>
public class WriterScreenTests
{
    [Theory]
    [InlineData("x:properties", WriterTabs.Write)]
    [InlineData("problems", WriterTabs.Write)]
    [InlineData("x:checklist", WriterTabs.Write)]
    [InlineData("x:toolbox", WriterTabs.Add)]
    [InlineData("x:contents", WriterTabs.Media)]
    [InlineData("x:assistant", WriterTabs.Ai)] // Module.Ai's pane id
    [InlineData("seo", WriterTabs.Seo)]
    [InlineData("x:history", WriterTabs.Notes)]
    [InlineData("x:activity", WriterTabs.Notes)]
    public void A_pane_asked_for_picks_its_rail_tab(string pane, string tab) => WriterTabs.Of(pane).ShouldBe(tab);

    [Fact]
    public void Module_Seos_pane_is_the_SEO_tab() => WriterTabs.Of("module.seo:" + SeoKeys.PanelId).ShouldBe(WriterTabs.Seo);

    [Theory]
    [InlineData("x:templates")]
    [InlineData("x:output")]
    public void A_pane_the_Writer_has_none_of_picks_nothing(string pane) => WriterTabs.Of(pane).ShouldBeNull();
}
