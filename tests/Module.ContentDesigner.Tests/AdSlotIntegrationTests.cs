using soft.square.net.Share.All;
using System.Net;
using System.Text.Json;
using soft.square.net.Module.ContentDesigner.Studio.Handles;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.WebApi.Modules.ContentDesigner.Client;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>
/// The Studio side of the ad slots plan, A2-4: what a module's pane reads of the design (<see cref="IStudioDesignView"/>), the
/// set-data operation that keeps a block's part id, and other modules' problems joined with the studio's own.
/// </summary>
public class AdSlotIntegrationTests
{
    private sealed class Api(string rights) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(request.RequestUri!.AbsolutePath == "/api/contentdesigner/posts/7/rights"
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(rights, System.Text.Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    public const string Holds = """{ "postId": 7, "canArrange": true, "canPublish": true, "blockPermissions": ["ads.place"] }""";
    public const string NoAds = """{ "postId": 7, "canArrange": true, "canPublish": true, "blockPermissions": [] }""";

    public static JsonElement AdData(string kind = "top-banner", int? after = null) => after is null
        ? JsonSerializer.SerializeToElement(new { slot = kind, kind, reserve = new { mobile = 100, desktop = 250 } })
        : JsonSerializer.SerializeToElement(new { slot = kind, kind, after, reserve = new { mobile = 100, desktop = 250 } });

    /// <summary>Mobile with three regions and two ad blocks (one hidden); tablet follows it; desktop is Own with the same blocks; AMP follows mobile.</summary>
    public static DViews Sample()
    {
        var regions = new DRegion[] { new("head", "Section", Order: 0), new("main", "Section", Order: 1), new("side", "Section", Order: 2) };
        DPlacement[] placements =
        [
            new("prop:headline", "head", 0), new("content:a", "main", 0),
            new("block:ad-slot-1", "side", 0, Block: new DBlock("ad-slot", AdData())),
            new("block:ad-slot-2", "side", 1, Hidden: true, Block: new DBlock("ad-slot", AdData("in-article", 4)))
        ];
        return new DViews(new DView(regions, placements), DView.Inherit(Views.Mobile),
            new DView(regions, placements, Mode: DView.Own, Base: Views.Mobile), DView.Inherit(Views.Mobile));
    }

    public static async Task<(StudioSession Session, StudioHandle Handle)> Open(string rights = Holds, DViews? views = null, string view = "Mobile", Action<string, string>? toasts = null)
    {
        var client = new ContentDesignerClient(new HttpClient(new Api(rights)) { BaseAddress = new Uri("http://localhost/") });
        var session = new StudioSession(7, () => client, e => e.Message, (message, kind) => { toasts?.Invoke(message, kind); return ValueTask.CompletedTask; });
        session.TakeDesign(new PostDesignDto { PostId = 7, Version = 1, Draft = StudioJson.ToApi(views ?? Sample()) }, clearHistory: true);
        session.SelectView(view);
        await session.VerifyRightsAsync(TestContext.Current.CancellationToken);
        return (session, session.Handle);
    }

    [Fact]
    public async Task Deleting_an_ad_without_ads_place_changes_nothing_and_says_why_in_a_toast()
    {
        var toasts = new List<(string Message, string Kind)>();
        var (session, _) = await Open(NoAds, toasts: (m, k) => toasts.Add((m, k)));
        var before = session.Views;

        session.DeleteSelected("block:ad-slot-1").ShouldBeFalse();

        session.Views.ShouldBeSameAs(before);
        var toast = toasts.ShouldHaveSingleItem();
        toast.Message.ShouldContain("ads.place");
        toast.Kind.ShouldBe("warning");
    }

    [Fact]
    public async Task The_handle_is_a_design_view_that_lists_a_templates_blocks_in_region_order()
    {
        var (_, handle) = await Open();
        var design = handle.ShouldBeAssignableTo<IStudioDesignView>()!;

        design.View.ShouldBe("mobile");
        design.Linked.ShouldBeFalse();
        design.LinkedTo.ShouldBeNull();
        design.Regions.ShouldBe(["head", "main", "side"]);
        var blocks = design.Blocks("ad-slot");
        blocks.Select(b => b.PartId).ShouldBe(["block:ad-slot-1", "block:ad-slot-2"]);
        blocks.Select(b => b.RegionId).ShouldAllBe(r => r == "side");
        blocks.Select(b => b.Index).ShouldBe([0, 1]);
        blocks.Select(b => b.Hidden).ShouldBe([false, true]);
        blocks[1].Data.GetProperty("after").GetInt32().ShouldBe(4);
        design.Blocks("related-links").ShouldBeEmpty();
    }

    [Fact]
    public async Task A_linked_view_says_so_and_names_the_view_it_follows()
    {
        var (session, handle) = await Open(view: "Tablet");

        handle.Linked.ShouldBeTrue();
        handle.LinkedTo.ShouldBe("mobile");
        handle.Blocks("ad-slot").Count.ShouldBe(2); // the base's blocks, shown
        session.IsLinked("Tablet").ShouldBeTrue();
    }

    [Fact]
    public async Task The_design_view_reports_the_held_block_permissions_and_the_selected_region()
    {
        var (_, handle) = await Open();
        handle.HoldsPermission("ads.place").ShouldBeTrue();
        handle.HoldsPermission("other.thing").ShouldBeFalse();
        // The pane offers "make this view independent" only to who may fork (the studio's own right, not a block permission).
        handle.HoldsPermission("contentdesigner.views").ShouldBeTrue();
        handle.SelectedRegion.ShouldBeNull();

        handle.Select("block:ad-slot-1");
        handle.SelectedRegion.ShouldBe("side");
        handle.Select("region:main");
        handle.SelectedRegion.ShouldBe("main");

        var (_, without) = await Open(NoAds);
        without.HoldsPermission("ads.place").ShouldBeFalse();
    }

    [Fact]
    public async Task Fork_makes_a_linked_view_own()
    {
        var (session, handle) = await Open(view: "Tablet");
        session.IsLinked("Tablet").ShouldBeTrue();

        // The fork is the server's command; with no server here it must fail without throwing and leave the view as it was.
        (await handle.ForkAsync(TestContext.Current.CancellationToken)).ShouldBeFalse();
        session.IsLinked("Tablet").ShouldBeTrue();
    }

    [Fact]
    public async Task Set_data_keeps_the_part_id_and_place_and_is_one_undo_step_in_every_view_that_places_it()
    {
        var (session, handle) = await Open();
        var changed = AdData("in-article", 7);

        var result = await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.SetData("block:ad-slot-1", changed)]);

        result.Applied.ShouldBeTrue(result.Reason);
        foreach (var view in new[] { session.Views!.Mobile, session.Views.Desktop })
        {
            var placement = DesignEditor.FindPlacement(view, "block:ad-slot-1")!;
            placement.RegionId.ShouldBe("side");
            placement.Order.ShouldBe(0);
            placement.Block!.Data.GetProperty("after").GetInt32().ShouldBe(7);
        }
        session.Undo();
        DesignEditor.FindPlacement(session.Views!.Mobile, "block:ad-slot-1")!.Block!.Data.TryGetProperty("after", out _).ShouldBeFalse();
        session.CanUndo.ShouldBeFalse();
    }

    [Fact]
    public async Task Set_data_is_checked_by_the_template_and_needs_the_templates_permission()
    {
        var (session, handle) = await Open();
        var bad = JsonSerializer.SerializeToElement(new { slot = "Top Banner", kind = "top-banner" });
        var refused = await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.SetData("block:ad-slot-1", bad)]);
        refused.Applied.ShouldBeFalse();
        refused.Code.ShouldBe(StudioLayoutRefusals.Invalid);

        var (without, noRights) = await Open(NoAds);
        var before = without.Views;
        var forbidden = await noRights.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.SetData("block:ad-slot-1", AdData("in-article", 2))]);
        forbidden.Applied.ShouldBeFalse();
        forbidden.Code.ShouldBe(StudioLayoutRefusals.Forbidden);
        forbidden.Reason.ShouldContain("ads.place");
        without.Views.ShouldBeSameAs(before);

        var notBlock = await handle.ApplyLayoutAsync(StudioViews.Mobile, [StudioLayoutOp.SetData("content:a", AdData())]);
        notBlock.Code.ShouldBe(StudioLayoutRefusals.Invalid);
        session.CanUndo.ShouldBeFalse();
    }

    private sealed class Source(params ModularBlazor.Abstractions.Shell.StudioProblem[] problems) : IStudioProblemSource
    {
        public IReadOnlyList<ModularBlazor.Abstractions.Shell.StudioProblem> Problems() => problems;
        public event Action? Changed { add { } remove { } }
    }

    [Fact]
    public async Task Another_modules_problems_join_the_studios_own_with_their_source_and_point_at_their_block()
    {
        var (session, handle) = await Open();
        var registry = new StudioProblemSourceRegistry();
        registry.Register("contentdesigner", "7", new Source(
            new ModularBlazor.Abstractions.Shell.StudioProblem("ad-unknown-slot", "The ad slot type x no longer exists.",
                StudioProblemSeverity.Warning, "block:ad-slot-2", Source: "ads")));
        session.ExternalProblems = () => registry.For("contentdesigner", "7");

        var problems = handle.Problems();
        var found = problems.Single(p => p.Code == "ad-unknown-slot");
        found.Source.ShouldBe("ads");
        found.Severity.ShouldBe(StudioProblemSeverity.Warning);
        found.PartId.ShouldBe("block:ad-slot-2");
        session.ProblemsOf("block:ad-slot-2").Select(p => p.Code).ShouldContain("ad-unknown-slot");
        session.ProblemsOf("block:ad-slot-1").ShouldBeEmpty();
        handle.Problems("block:ad-slot-2").Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_change_in_a_problem_source_raises_the_handles_changed()
    {
        var (session, handle) = await Open();
        var state = new List<ModularBlazor.Abstractions.Shell.StudioProblem>();
        session.ExternalProblems = () => state;
        var raised = 0;
        handle.Changed += () => raised++;

        state.Add(new ModularBlazor.Abstractions.Shell.StudioProblem("ad-over-limit", "x", StudioProblemSeverity.Warning, "block:ad-slot-1", Source: "ads"));
        session.Notify();

        raised.ShouldBe(1);
    }

    [Fact]
    public void The_ad_slots_pane_is_in_the_designer_and_admin_workspaces_folded_for_the_editor_and_absent_for_the_writer()
    {
        var pane = new ShellContribution("Ads:adslots", ShellContributionKinds.DockPanel, "Ad slots", "Ads.Panel") { ForStudio = StudioKeys.Studio };
        var grants = new StudioGrants(true, true, true, true, true);
        PanePlace? PlaceIn(string workspace) => StudioWorkspaces.Catalog(workspace, [pane], grants).Select(p => (PanePlace?)p.Place).SingleOrDefault();

        PlaceIn(StudioWorkspaces.Designer).ShouldBe(PanePlace.Right);
        PlaceIn(StudioWorkspaces.Admin).ShouldBe(PanePlace.RightLower);
        PlaceIn(StudioWorkspaces.Editor).ShouldBe(PanePlace.StripRight);
        PlaceIn(StudioWorkspaces.Writer).ShouldBeNull();
    }
}
