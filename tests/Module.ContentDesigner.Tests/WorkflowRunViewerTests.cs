using soft.square.net.Module.ContentDesigner.Studio;

namespace soft.square.net.Module.ContentDesigner.Tests;

public class WorkflowRunViewerTests
{
    [Theory]
    [InlineData("http://host/contentdesigner/studio/1", null)]
    [InlineData("http://host/contentdesigner/studio/1?focus=1&workflowRun=d6a23d089dad27a", "d6a23d089dad27a")]
    [InlineData("http://host/contentdesigner/studio/1?workflowRun=", null)]
    [InlineData("http://host/contentdesigner/studio/1?workflowRun=..%2Fdefinitions", null)]
    [InlineData("http://host/contentdesigner/studio/1?workflowRun=%22%3E%3Cscript%3E", null)]
    [InlineData("http://host/contentdesigner/studio/1?xworkflowRun=abc", null)]
    public void The_run_comes_from_the_address_and_is_an_id_or_nothing(string uri, string? run) =>
        WorkflowRunViewer.RunInAddress(uri).ShouldBe(run);

    [Fact]
    public void A_longer_value_than_an_id_is_nothing() =>
        WorkflowRunViewer.RunInAddress("http://host/s/1?workflowRun=" + new string('a', 129)).ShouldBeNull();

    [Fact]
    public void The_frame_shows_that_run_as_the_viewer_of_this_tenant()
    {
        var address = WorkflowRunViewer.Address(new Uri("http://gateway:1/"), "acme", "d6a23d089dad27a", "en")!;

        address.AbsoluteUri.ShouldBe("http://gateway:1/studio/elsa/workflows/instances/d6a23d089dad27a/view?tenant=acme&viewer=1&culture=en");
        var frame = WorkflowRunViewer.Frame(address, "Run \"x\"");
        frame.ShouldContain("tenant=acme&amp;viewer=1&amp;culture=en\"");
        frame.ShouldContain("title=\"Run &quot;x&quot;\"");
    }
}
