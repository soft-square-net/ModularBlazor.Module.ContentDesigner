using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>The studio's side of the Personalized Formatter: applying a format is a design edit with its undo.</summary>
public class FormatsStudioTests
{
    private static StudioSession Open(DViews views)
    {
        var session = new StudioSession(7, () => throw new InvalidOperationException("No API in tests."), e => e.Message, (_, _) => ValueTask.CompletedTask);
        session.TakeDesign(new PostDesignDto { PostId = 7, Version = 1, Draft = StudioJson.ToApi(views) }, clearHistory: true);
        return session;
    }

    private static DViews Sample() => new(
        new DView([new DRegion("body", "Section")], [new DPlacement("content:a", "body", 0)]),
        DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile), DView.Inherit(Views.Mobile));

    [Fact]
    public void Applying_a_format_is_one_undo_step_and_keeps_the_arrangement()
    {
        var session = Open(Sample());

        session.ApplyFormat("full-visual").ShouldBeTrue();
        session.Views!.Format.ShouldBe("full-visual");
        session.Dirty.ShouldBeTrue();
        DesignEditor.FindPlacement(session.Views.Mobile, "content:a").ShouldNotBeNull();

        session.ApplyFormat("full-visual").ShouldBeFalse(); // the same format again changes nothing

        session.Undo();
        session.Views!.Format.ShouldBeNull();
        session.Dirty.ShouldBeFalse();

        session.Redo();
        session.ApplyFormat(null).ShouldBeTrue(); // "Use my arrangement"
        session.Views!.Format.ShouldBeNull();
    }

    [Fact]
    public void The_format_goes_to_the_api_and_comes_back()
    {
        var views = Sample() with { Format = "full-skim" };
        StudioJson.ToApi(views).Format.ShouldBe("full-skim");
        StudioJson.From(StudioJson.ToApi(views)).Format.ShouldBe("full-skim");
    }

    [Theory]
    [InlineData("Mobile", "mobile")]
    [InlineData("Tablet", "tablet")]
    [InlineData("Desktop", "desktop")]
    [InlineData("Amp", "mobile")]
    public void Formats_are_ranked_for_the_current_views_device(string view, string device)
    {
        var session = Open(Sample());
        session.SelectView(view);
        session.FormatDevice.ShouldBe(device);
    }
}
