using soft.square.net.ContentDesigner.Rendering;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Rendering;

/// <summary>
/// The independent views plan (V1) changes how views are kept, not what a page shows: a design migrated to schema 2,
/// once or twice, renders the very HTML its schema 1 form rendered.
/// </summary>
public class MigratedViewsRenderingTests
{
    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(false, "ar")]
    [InlineData(true, "ar")]
    public async Task A_migrated_design_renders_the_same_html(bool amp, string? culture)
    {
        var ct = TestContext.Current.CancellationToken;
        var legacy = Samples.Design(); // schema 1: inheritsFrom only
        var once = ViewsMigration.Migrate(legacy);
        var twice = ViewsMigration.Migrate(once);
        once.Schema.ShouldBe(DesignViews.CurrentSchema);

        var before = await Bench.Workbench().RenderDraftAsync(legacy, Samples.Post(), amp, culture, ct);
        var after = await Bench.Workbench().RenderDraftAsync(once, Samples.Post(), amp, culture, ct);
        var again = await Bench.Workbench().RenderDraftAsync(twice, Samples.Post(), amp, culture, ct);

        Page(after).ShouldBe(Page(before));
        Page(again).ShouldBe(Page(before));
    }

    /// <summary>A rendered page compared by value (its AMP issues are a list).</summary>
    private static string Page(RenderedPage page) =>
        $"{page.Html}\n{page.Amp} {page.CssBytes}\n{string.Join("\n", page.AmpIssues)}";
}
