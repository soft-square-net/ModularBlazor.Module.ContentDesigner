namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Core;

/// <summary>The design diff reads like an editor's account of a change, view by view.</summary>
public class DesignDiffTests
{
    private static readonly string Image = "content:" + Samples.Image;

    private static DesignViews Edit(Func<ViewDesign, ViewDesign> mobile)
    {
        var design = Samples.Design();
        return design with { Mobile = mobile(design.Mobile) };
    }

    private static ViewDesign WithPlacement(ViewDesign view, string part, Func<Placement, Placement> change) =>
        view with { Placements = [.. view.AllPlacements.Select(p => p.Part == part ? change(p) : p)] };

    private static IReadOnlyList<DesignChange> MobileChanges(DesignViews before, DesignViews after) =>
        DesignDiffer.Compare(before, after).Views.Single(v => v.View == "mobile").Changes;

    [Fact]
    public void TheSameDesignHasNoChanges()
    {
        var diff = DesignDiffer.Compare(Samples.Design(), Samples.Design());

        diff.Changed.ShouldBeFalse();
        diff.Views.Select(v => v.View).ShouldBe(["mobile", "tablet", "desktop", "amp"]);
    }

    [Fact]
    public void AViewThatInheritsInBothHasNoChangesOfItsOwn()
    {
        var after = Edit(m => WithPlacement(m, "prop:headline", p => p with { Hidden = true }));

        var diff = DesignDiffer.Compare(Samples.Design(), after);

        var tablet = diff.Views.Single(v => v.View == "tablet");
        tablet.InheritsFrom.ShouldBe("mobile");
        tablet.Changed.ShouldBeFalse();
        diff.Views.Single(v => v.View == "mobile").Changes.ShouldHaveSingleItem().Op.ShouldBe(DesignChangeOps.Hidden);
    }

    [Fact]
    public void HidingAndShowingArePlainChanges()
    {
        var hidden = Edit(m => WithPlacement(m, "prop:author", p => p with { Hidden = true }));

        MobileChanges(Samples.Design(), hidden).ShouldHaveSingleItem()
            .ShouldBe(new DesignChange(DesignChangeOps.Hidden, DesignTargets.Placement, "prop:author"));
        MobileChanges(hidden, Samples.Design()).ShouldHaveSingleItem().Op.ShouldBe(DesignChangeOps.Shown);
    }

    [Fact]
    public void AMoveToAnotherRegionSaysFromWhereToWhere()
    {
        var after = Edit(m => WithPlacement(m, "prop:author", p => p with { RegionId = "body", Order = 5 }));

        var move = MobileChanges(Samples.Design(), after).ShouldHaveSingleItem();

        move.Op.ShouldBe(DesignChangeOps.Moved);
        move.Id.ShouldBe("prop:author");
        move.From.ShouldBe(new DesignPosition("head", 3));
        move.To.ShouldBe(new DesignPosition("body", 2));
    }

    [Fact]
    public void OnlyThePartThatMovedIsMovedNotTheOnesItPassed()
    {
        // The date goes first in the head: the four parts it passed shift, but only the date moved.
        var after = Edit(m => WithPlacement(m, "prop:datePublished", p => p with { Order = -1 }));

        var move = MobileChanges(Samples.Design(), after).ShouldHaveSingleItem();

        move.Id.ShouldBe("prop:datePublished");
        move.From.ShouldBe(new DesignPosition("head", 4));
        move.To.ShouldBe(new DesignPosition("head", 0));
    }

    [Fact]
    public void APartAddedOrTakenOutShiftsNothingElse()
    {
        var removed = Edit(m => m with { Placements = [.. m.AllPlacements.Where(p => p.Part != "prop:headline")] });

        var change = MobileChanges(Samples.Design(), removed).ShouldHaveSingleItem();
        change.Op.ShouldBe(DesignChangeOps.Removed);
        change.From.ShouldBe(new DesignPosition("head", 0));

        var added = MobileChanges(removed, Samples.Design()).ShouldHaveSingleItem();
        added.Op.ShouldBe(DesignChangeOps.Added);
        added.To.ShouldBe(new DesignPosition("head", 0));
    }

    [Fact]
    public void SpansTokensAndDisplaysAreNamedWithTheirValues()
    {
        var after = Edit(m => WithPlacement(m, Image, p => p with
        {
            Span = "6",
            Tokens = Samples.Tokens(("width", "wide")),
            Display = "card"
        }) with { Regions = [.. m.AllRegions.Select(r => r.Id == "body" ? r with { Tokens = Samples.Tokens(("columns", "2")) } : r)] });

        var changes = MobileChanges(Samples.Design(), after);

        changes.ShouldContain(new DesignChange(DesignChangeOps.Changed, DesignTargets.Placement, Image, DesignProperties.Span, null, "6"));
        changes.ShouldContain(new DesignChange(DesignChangeOps.Changed, DesignTargets.Placement, Image, DesignProperties.Display, null, "card"));
        changes.Single(c => c.Target == DesignTargets.Placement && c.Property == DesignProperties.Tokens).Tokens!
            .ShouldBe([new TokenChange("width", null, "wide")]);
        changes.Single(c => c.Target == DesignTargets.Region).Tokens!.ShouldBe([new TokenChange("columns", "1", "2")]);
        changes.Count.ShouldBe(4);
    }

    [Fact]
    public void NodeOverridesInsideADisplayAreListedByNode()
    {
        var styled = Edit(m => WithPlacement(m, Image, p => p with
        {
            Nodes = [new NodeOverride("caption", Samples.Tokens(("size", "sm"))), new NodeOverride("credit", Hidden: true)]
        }));
        var changes = MobileChanges(Samples.Design(), styled);

        changes.Single(c => c.Node == "caption").ShouldBe(new DesignChange(DesignChangeOps.Added, DesignTargets.Node, Image,
            Tokens: [new TokenChange("size", null, "sm")], Node: "caption"), new DesignChangeComparer());
        changes.Single(c => c.Node == "credit").Op.ShouldBe(DesignChangeOps.Hidden);
    }

    [Fact]
    public void AViewThatStopsInheritingSaysSoAndListsWhatItShowsDifferently()
    {
        var design = Samples.Design();
        var own = design.Mobile with { Placements = [.. design.Mobile.AllPlacements.Where(p => p.Part != "prop:author")] };
        var after = design with { Tablet = own };

        var tablet = DesignDiffer.Compare(design, after).Views.Single(v => v.View == "tablet");

        tablet.Changes[0].ShouldBe(new DesignChange(DesignChangeOps.Changed, DesignTargets.View, "tablet", DesignProperties.Inherits, "mobile", null));
        tablet.Changes.Skip(1).ShouldHaveSingleItem().Op.ShouldBe(DesignChangeOps.Removed);
    }

    [Fact]
    public void TheFormatIsComparedOnce()
    {
        var diff = DesignDiffer.Compare(Samples.Design(), Samples.Design() with { Format = "full-visual" });

        diff.FormatChanged.ShouldBeTrue();
        diff.FormatAfter.ShouldBe("full-visual");
        diff.Views.ShouldAllBe(v => !v.Changed);
    }

    [Fact]
    public void ARegionRemovedTakesItsPlacementsWithIt()
    {
        var after = Edit(m => m with
        {
            Regions = [.. m.AllRegions.Where(r => r.Id != "head")],
            Placements = [.. m.AllPlacements.Where(p => p.RegionId != "head")]
        });

        var changes = MobileChanges(Samples.Design(), after);

        changes.Count(c => c.Op == DesignChangeOps.Removed && c.Target == DesignTargets.Region).ShouldBe(1);
        changes.Count(c => c.Op == DesignChangeOps.Removed && c.Target == DesignTargets.Placement).ShouldBe(5);
        // The body row moved up to the first place of the page: the only region left, it kept its order.
        changes.ShouldNotContain(c => c.Op == DesignChangeOps.Moved);
    }

    /// <summary>Records with lists compare by reference: this compares them by value.</summary>
    private sealed class DesignChangeComparer : IEqualityComparer<DesignChange>
    {
        public bool Equals(DesignChange? x, DesignChange? y) =>
            System.Text.Json.JsonSerializer.Serialize(x) == System.Text.Json.JsonSerializer.Serialize(y);

        public int GetHashCode(DesignChange obj) => 0;
    }
}
