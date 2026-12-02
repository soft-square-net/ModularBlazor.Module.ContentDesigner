using soft.square.net.WebApi.Modules.ContentDesigner.Core.TemplateAggregate;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Core;

/// <summary>Displays D2 in the design model: the body part (formerly items), a placement's display, a template's migration.</summary>
public class DisplaysModelTests
{
    [Fact]
    public void The_old_items_part_reads_as_the_body_and_is_written_as_body()
    {
        PartRef.TryParse("items", out var part).ShouldBeTrue();
        part.ShouldBe(PartRef.Body);
        part.ToString().ShouldBe("body");
        PartRef.IsBody("items").ShouldBeTrue();
        PartRef.IsBody("body").ShouldBeTrue();
        PartRef.IsBody("content:body").ShouldBeFalse();
    }

    [Fact]
    public void A_checked_view_names_the_body_by_its_new_name()
    {
        var view = new ViewDesign([new("a", RegionKind.Section)], [new("items", "a")]).Checked("v");

        view.AllPlacements.ShouldHaveSingleItem().Part.ShouldBe("body");
        Should.Throw<DomainException>(() => new ViewDesign([new("a", RegionKind.Section)], [new("items", "a"), new("body", "a", 1)]).Checked("v"))
            .Message.ShouldContain("placed twice");
    }

    [Fact]
    public void Only_a_content_shows_through_a_display_and_its_key_is_DynamicFields_kind()
    {
        Should.NotThrow(() => new ViewDesign([new("a", RegionKind.Section)], [new("content:x", "a", Display: "list-item")]).Checked("v"));
        Should.Throw<DomainException>(() => new ViewDesign([new("a", RegionKind.Section)], [new("prop:headline", "a", Display: "card")]).Checked("v"));
        Should.Throw<DomainException>(() => new ViewDesign([new("a", RegionKind.Section)], [new("body", "a", Display: "card")]).Checked("v"));
        Should.Throw<DomainException>(() => new ViewDesign([new("a", RegionKind.Section)], [new("content:x", "a", Display: "Card")]).Checked("v"));
        Should.Throw<DomainException>(() => new ViewDesign([new("a", RegionKind.Section)], [new("content:x", "a", Display: "")]).Checked("v"));
    }

    [Fact]
    public void A_placement_s_display_survives_JSON()
    {
        var views = DesignViews.Starter.With(ViewKind.Mobile,
            new ViewDesign([new("a", RegionKind.Section)], [new("content:x", "a", Display: "card", BlockTemplateId: 3)]));

        var back = JsonSerializer.Deserialize<DesignViews>(JsonSerializer.Serialize(views))!;

        back.Mobile.AllPlacements.ShouldHaveSingleItem().Display.ShouldBe("card");
        back.Mobile.AllPlacements[0].BlockTemplateId.ShouldBe(3);
    }

    [Fact]
    public void A_template_records_its_migration_and_can_forget_it()
    {
        var template = BlockTemplate.Create("Wide image", "block.image", ViewKind.Mobile, null, null, null, null, "editor-1", TestClock.Start);
        template.MigratedTo.ShouldBeNull();

        template.Migrate("display:template-1", """{"display":"template-1","placements":[]}""", TestClock.Start);

        template.MigratedTo.ShouldBe("display:template-1");
        template.MigratedAt.ShouldBe(TestClock.Start);
        template.MigrationJson.ShouldNotBeNull();
        Should.Throw<DomainException>(() => template.Migrate("", null, TestClock.Start));

        template.Unmigrate();

        template.MigratedTo.ShouldBeNull();
        template.MigrationJson.ShouldBeNull();
        template.MigratedAt.ShouldBeNull();
    }
}
