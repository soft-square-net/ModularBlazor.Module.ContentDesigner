using System.Text.Json;
using soft.square.net.WebApi.Modules.ContentDesigner.Core.PostDesignAggregate;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Core;

/// <summary>
/// The independent views plan, phase V1: views of schema 2 (Linked or Own, with a base and its version), the migration
/// from schema 1, the view commands (fork, link, re-sync) and their checks.
/// </summary>
public class IndependentViewsTests
{
    private static readonly DateTimeOffset Now = TestClock.Start;

    /// <summary>Every design the tests keep, as schema 1 held them (inheritsFrom only).</summary>
    public static TheoryData<string> Fixtures => [.. FixtureViews.Keys];

    private static readonly Dictionary<string, Func<DesignViews>> FixtureViews = new()
    {
        ["sample"] = Samples.Design,
        ["starter"] = () => Legacy(DesignViews.Starter),
        ["starter-news"] = () => Legacy(DesignViews.StarterFor([.. Samples.NewsKind.Values.Select(v => new KindValue(v.Key, v.Required, v.SchemaProperty))])),
        ["all-own"] = () => { var d = Samples.Design(); return d with { Tablet = d.Mobile, Amp = d.Mobile }; },
        ["chain"] = () => { var d = Samples.Design(); return d with { Amp = ViewDesign.Inherit(ViewKind.Desktop), Tablet = ViewDesign.Inherit(ViewKind.Desktop) }; },
        ["json-v1"] = () => JsonSerializer.Deserialize<DesignViews>(
            JsonSerializer.Serialize(Legacy(Samples.Design()), JsonSerializerOptions.Web).Replace("\"schema\":2,", ""), JsonSerializerOptions.Web)!,
    };

    /// <summary>The views as a schema 1 design held them: inheritsFrom, no mode, no base.</summary>
    private static DesignViews Legacy(DesignViews views) => new(
        Old(views.Mobile), Old(views.Tablet), Old(views.Desktop), Old(views.Amp));

    private static ViewDesign Old(ViewDesign view) => new(view.Regions, view.Placements, view.LinkedTo);

    private static string Json(DesignViews views) => JsonSerializer.Serialize(views, JsonSerializerOptions.Web);

    // ───────────── migration ─────────────

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Migrating_a_design_twice_changes_nothing_the_second_time(string fixture)
    {
        var views = FixtureViews[fixture]();
        ViewsMigration.Needs(views).ShouldBeTrue();

        var once = ViewsMigration.Migrate(views);
        var twice = ViewsMigration.Migrate(once);

        ViewsMigration.Needs(once).ShouldBeFalse();
        twice.ShouldBeSameAs(once);
        ViewsMigration.Needs(once.Checked()).ShouldBeFalse();
        once.Schema.ShouldBe(DesignViews.CurrentSchema);
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Migration_keeps_what_every_view_shows(string fixture)
    {
        var views = FixtureViews[fixture]();
        var migrated = ViewsMigration.Migrate(views);
        foreach (var view in ViewKinds.All)
            migrated.Resolve(view).ShouldMatch(views.Resolve(view));
    }

    [Fact]
    public void Migration_links_inheriting_views_and_bases_the_others_on_mobile()
    {
        var migrated = ViewsMigration.Migrate(Samples.Design());

        migrated.Mobile.Mode.ShouldBe(ViewMode.Own);
        migrated.Mobile.Base.ShouldBeNull();
        migrated.Tablet.ShouldSatisfyAllConditions(v => v.Mode.ShouldBe(ViewMode.Linked), v => v.Base.ShouldBe(ViewKind.Mobile), v => v.InheritsFrom.ShouldBe(ViewKind.Mobile));
        migrated.Amp.Mode.ShouldBe(ViewMode.Linked);
        migrated.Desktop.Mode.ShouldBe(ViewMode.Own);
        migrated.Desktop.Base.ShouldBe(ViewKind.Mobile);
        migrated.Desktop.BaseVersion.ShouldBe(ViewsMigration.VersionOf(migrated.Mobile));
    }

    [Fact]
    public void The_starter_has_mobile_as_base_and_the_other_views_linked_to_it()
    {
        var starter = DesignViews.Starter;
        starter.Schema.ShouldBe(DesignViews.CurrentSchema);
        starter.Mobile.Mode.ShouldBe(ViewMode.Own);
        foreach (var view in new[] { ViewKind.Tablet, ViewKind.Desktop, ViewKind.Amp })
        {
            starter[view].Mode.ShouldBe(ViewMode.Linked);
            starter[view].Base.ShouldBe(ViewKind.Mobile);
        }
        ViewsMigration.Needs(starter).ShouldBeFalse();
    }

    [Fact]
    public void A_version_is_the_same_whatever_order_the_tokens_were_written_in()
    {
        var view = Samples.Design().Desktop;
        var reordered = view with
        {
            Regions = [.. view.AllRegions.Select(r => r.Tokens is null ? r : r with { Tokens = r.Tokens.Reverse().ToDictionary(t => t.Key, t => t.Value) })]
        };
        ViewsMigration.VersionOf(reordered).ShouldBe(ViewsMigration.VersionOf(view));
        ViewsMigration.VersionOf(view).Length.ShouldBe(ViewsMigration.VersionLength);
        ViewsMigration.VersionOf(Samples.Design().Mobile).ShouldNotBe(ViewsMigration.VersionOf(view));
    }

    // ───────────── checks ─────────────

    [Fact]
    public void Views_linked_in_a_loop_are_refused()
    {
        var views = Samples.Design() with { Mobile = ViewDesign.Linked(ViewKind.Tablet), Tablet = ViewDesign.Linked(ViewKind.Mobile) };
        Should.Throw<DomainException>(() => views.Checked());
    }

    [Fact]
    public void A_linked_view_has_no_regions_of_its_own()
    {
        var design = Samples.Design();
        var views = design with { Tablet = design.Mobile with { Mode = ViewMode.Linked, Base = ViewKind.Mobile, InheritsFrom = ViewKind.Mobile } };
        Should.Throw<DomainException>(() => views.Checked());
    }

    [Fact]
    public void An_own_view_needs_a_base_that_exists()
    {
        var design = ViewsMigration.Migrate(Samples.Design());
        Should.Throw<DomainException>(() => (design with { Desktop = design.Desktop with { Base = ViewKind.Desktop } }).Checked());
        Should.Throw<DomainException>(() => (design with { Desktop = design.Desktop with { BaseVersion = "NOT-HEX" } }).Checked());
    }

    [Fact]
    public void An_amp_view_linked_to_a_view_with_blocks_that_are_not_amp_ready_is_reported()
    {
        var problems = DesignRules.Check(Samples.Design().Checked(), 2,
            RulesContext(key => key == "block.image" ? new RendererSupport(true, false) : new RendererSupport(true, true)));

        problems.ShouldContain(p => p.Code == DesignRules.Codes.AmpRenderer && p.View == ViewKind.Amp && p.Message.Contains("linked"));
    }

    [Fact]
    public void Mobile_missing_a_block_that_desktop_shows_is_a_warning()
    {
        var design = Samples.Design();
        var views = design with
        {
            Mobile = design.Mobile with { Placements = [.. design.Mobile.AllPlacements.Where(p => p.Part != "prop:author")] }
        };

        var problem = DesignRules.Check(views.Checked(), 2, RulesContext()).Where(p => p.Code == DesignRules.Codes.MobileMissing).ShouldHaveSingleItem();
        problem.Severity.ShouldBe(ProblemSeverity.Warning);
        problem.View.ShouldBe(ViewKind.Mobile);
        // The path names the block where the desktop view shows it, for the studio's "go to".
        problem.Path.ShouldBe($"/desktop/placements/{views.Resolve(ViewKind.Desktop).AllPlacements.ToList().FindIndex(p => p.Part == "prop:author")}");
        DesignRules.Check(Samples.Design().Checked(), 2, RulesContext()).ShouldNotContain(p => p.Code == DesignRules.Codes.MobileMissing);
    }

    private static DesignContext RulesContext(Func<string, RendererSupport>? renderers = null)
    {
        var post = Samples.Post();
        return new DesignContext("post.news", 2,
            [.. Samples.Kind.Values.Select(v => new KindValue(v.Key, v.Required, v.SchemaProperty))],
            PostDocuments.Contents(post),
            post.Contents.Select(c => Samples.Block(c.FieldKey)).DistinctBy(f => f.Key)
                .ToDictionary(f => f.Key, f => (IReadOnlyDictionary<string, IReadOnlyList<string>>)f.Styles.ToDictionary(s => s.Key, s => s.Values)),
            new Dictionary<int, BlockTemplateRef>(),
            renderers ?? (_ => new RendererSupport(true, true)));
    }

    // ───────────── fork, link, re-sync ─────────────

    [Fact]
    public void Forking_a_linked_view_copies_its_base_and_remembers_the_version()
    {
        var views = ViewOps.Fork(Samples.Design(), ViewKind.Tablet);

        views.Tablet.Mode.ShouldBe(ViewMode.Own);
        views.Tablet.Base.ShouldBe(ViewKind.Mobile);
        views.Tablet.BaseVersion.ShouldBe(ViewsMigration.VersionOf(views.Mobile));
        views.Tablet.ShouldMatch(views.Mobile);
        views.Amp.Mode.ShouldBe(ViewMode.Linked); // nothing else changes
    }

    [Fact]
    public void An_own_view_is_forked_only_from_a_view_named()
    {
        Should.Throw<DomainException>(() => ViewOps.Fork(Samples.Design(), ViewKind.Desktop));
        Should.Throw<DomainException>(() => ViewOps.Fork(Samples.Design(), ViewKind.Desktop, ViewKind.Desktop));

        var views = ViewOps.Fork(Samples.Design(), ViewKind.Mobile, ViewKind.Desktop);
        views.Mobile.ShouldMatch(Samples.Design().Desktop);
        views.Mobile.Base.ShouldBe(ViewKind.Desktop);
    }

    [Fact]
    public void Linking_drops_the_copy_and_refuses_loops()
    {
        var views = ViewOps.Link(Samples.Design(), ViewKind.Desktop, ViewKind.Mobile);
        views.Desktop.Mode.ShouldBe(ViewMode.Linked);
        views.Resolve(ViewKind.Desktop).ShouldMatch(views.Mobile);

        Should.Throw<DomainException>(() => ViewOps.Link(Samples.Design(), ViewKind.Mobile, ViewKind.Tablet)); // tablet follows mobile
        Should.Throw<DomainException>(() => ViewOps.Link(Samples.Design(), ViewKind.Mobile, ViewKind.Mobile));
        var same = ViewsMigration.Migrate(Samples.Design());
        Json(ViewOps.Link(same, ViewKind.Tablet, ViewKind.Mobile)).ShouldBe(Json(same.Checked())); // already linked: unchanged
    }

    [Fact]
    public void A_resync_offers_the_base_changes_since_the_copy_and_marks_the_views_own_as_conflicts()
    {
        // Desktop is copied from Mobile; then Mobile hides the headline and drops the author, Desktop drops the author too
        // and spans its image wider.
        var copied = ViewOps.Fork(ViewsMigration.Migrate(Samples.Design()), ViewKind.Desktop, ViewKind.Mobile);
        var ancestor = copied.Mobile;
        var mobile = copied.Mobile with
        {
            Placements = [.. copied.Mobile.AllPlacements.Where(p => p.Part != "prop:author").Select(p => p.Part == "prop:headline" ? p with { Hidden = true } : p)]
        };
        var desktop = copied.Desktop with
        {
            Placements = [.. copied.Desktop.AllPlacements.Where(p => p.Part != "prop:author").Select(p => p.Part == "body" ? p with { Span = "2" } : p)]
        };
        var views = copied with { Mobile = mobile, Desktop = desktop };

        var compare = ViewOps.Compare(views, ViewKind.Desktop, ancestor);

        compare.AncestorFound.ShouldBeTrue();
        compare.UpToDate.ShouldBeFalse();
        compare.Changes.Select(c => c.Id).ShouldBe(["placement:prop:headline/hidden", "placement:prop:author/presence"], ignoreOrder: true);
        compare.Changes.ShouldAllBe(c => !c.Conflict); // the author is gone from both: applying changes nothing
        compare.ViewChanges.ShouldContain(c => c.Id == "body" && c.Property == DesignProperties.Span);

        var resynced = ViewOps.Resync(views, ViewKind.Desktop, ancestor, ["placement:prop:headline/hidden"]);
        resynced.Desktop.AllPlacements.Single(p => p.Part == "prop:headline").Hidden.ShouldBeTrue();
        resynced.Desktop.AllPlacements.Single(p => p.Part == "body").Span.ShouldBe("2"); // its own change stays
        resynced.Desktop.BaseVersion.ShouldBe(ViewsMigration.VersionOf(mobile));
        ViewOps.Compare(resynced, ViewKind.Desktop, mobile).UpToDate.ShouldBeTrue();

        Should.Throw<DomainException>(() => ViewOps.Resync(views, ViewKind.Desktop, ancestor, ["placement:nothing/hidden"]));
        Should.Throw<DomainException>(() => ViewOps.Compare(views, ViewKind.Tablet, null)); // linked: nothing to re-sync
    }

    [Fact]
    public void A_change_the_view_made_differently_is_a_conflict_left_out_by_default()
    {
        var copied = ViewOps.Fork(ViewsMigration.Migrate(Samples.Design()), ViewKind.Desktop, ViewKind.Mobile);
        var ancestor = copied.Mobile;
        var views = copied with
        {
            Mobile = copied.Mobile with { Placements = [.. copied.Mobile.AllPlacements.Select(p => p.Part == "body" ? p with { Span = "3" } : p)] },
            Desktop = copied.Desktop with { Placements = [.. copied.Desktop.AllPlacements.Select(p => p.Part == "body" ? p with { Span = "2" } : p)] },
        };

        ViewOps.Compare(views, ViewKind.Desktop, ancestor).Changes.ShouldHaveSingleItem().Conflict.ShouldBeTrue();
        ViewOps.Resync(views, ViewKind.Desktop, ancestor, null).Desktop.AllPlacements.Single(p => p.Part == "body").Span.ShouldBe("2");
        ViewOps.Resync(views, ViewKind.Desktop, ancestor, ["placement:body/span"]).Desktop.AllPlacements.Single(p => p.Part == "body").Span.ShouldBe("3");
    }

    // ───────────── as revisions ─────────────

    private static PostDesign Design() => PostDesign.Create(7, "pub-7", "post.news", 2, Samples.Design(), null, "editor-1", Now);

    [Fact]
    public void Each_view_command_is_one_revision_and_restoring_the_one_before_undoes_it()
    {
        var design = Design();
        var before = design.Draft;

        design.ForkView(ViewKind.Tablet, null, "editor-1", Now.AddMinutes(1));
        design.LinkView(ViewKind.Desktop, ViewKind.Mobile, "editor-1", Now.AddMinutes(2));
        design.LinkView(ViewKind.Desktop, ViewKind.Mobile, "editor-1", Now.AddMinutes(3)); // already: nothing recorded

        design.Recorded.Select(r => r.Kind).ShouldBe(["created", DesignRevisionKinds.Forked, DesignRevisionKinds.Linked]);
        design.Draft.Tablet.Mode.ShouldBe(ViewMode.Own);
        design.Draft.Desktop.Mode.ShouldBe(ViewMode.Linked);

        design.Restore(design.Recorded.ElementAt(1), "editor-1", Now.AddMinutes(4)); // undo the link
        design.Draft.Desktop.Mode.ShouldBe(ViewMode.Own);
        design.Draft.Tablet.Mode.ShouldBe(ViewMode.Own);
        design.Restore(design.Recorded.First(), "editor-1", Now.AddMinutes(5)); // undo the fork
        Json(design.Draft).ShouldBe(Json(before));
    }

    [Fact]
    public void Resyncing_records_one_revision()
    {
        var design = Design();
        var mobile = design.Draft.Mobile with { Placements = [.. design.Draft.Mobile.AllPlacements.Select(p => p.Part == "prop:headline" ? p with { Hidden = true } : p)] };
        var ancestor = design.Draft.Mobile;
        design.ReplaceDraft(design.Draft with { Mobile = mobile }, "editor-1", Now.AddMinutes(1));

        design.ResyncView(ViewKind.Desktop, ancestor, null, "editor-1", Now.AddMinutes(2));

        design.Recorded.Last().Kind.ShouldBe(DesignRevisionKinds.Resynced);
        design.Draft.Desktop.AllPlacements.Single(p => p.Part == "prop:headline").Hidden.ShouldBeTrue();
    }

    [Fact]
    public void Restoring_a_revision_of_schema_one_migrates_it()
    {
        var design = Design();
        var revision = design.Recorded.First();
        typeof(PostDesignRevision).GetProperty(nameof(PostDesignRevision.Views))!.SetValue(revision, Samples.Design()); // as stored before V1

        design.Restore(revision, "editor-1", Now.AddMinutes(1));

        design.Draft.Schema.ShouldBe(DesignViews.CurrentSchema);
        design.Draft.Tablet.Mode.ShouldBe(ViewMode.Linked);
        design.Draft.Desktop.Base.ShouldBe(ViewKind.Mobile);
        ViewsMigration.Needs(design.Draft).ShouldBeFalse();
    }
}
