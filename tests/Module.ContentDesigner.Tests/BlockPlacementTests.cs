using System.Text.Json;
using soft.square.net.Module.ContentDesigner.Studio;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>Where an added ad block goes: kind-aware (the caption says where the page shows it), the rest as put.</summary>
public sealed class BlockPlacementTests
{
    private static JsonElement Ad(string kind) => JsonSerializer.SerializeToElement(new { slot = kind, kind });

    private static DView Design() => AdSlotIntegrationTests.Sample().Mobile;

    [Fact]
    public void A_top_banner_opens_the_main_region_wherever_it_was_put()
    {
        BlockPlacement.For(Design(), "ad-slot", Ad("top-banner"), "side", int.MaxValue).ShouldBe(("main", 0));
    }

    [Fact]
    public void A_rail_goes_to_the_side_region_and_an_anchor_or_in_article_slot_stays_where_it_was_put()
    {
        BlockPlacement.For(Design(), "ad-slot", Ad("rail"), "main", 2).ShouldBe(("side", int.MaxValue));
        BlockPlacement.For(Design(), "ad-slot", Ad("mobile-anchor"), "main", 3).ShouldBe(("main", 3));
        BlockPlacement.For(Design(), "ad-slot", Ad("in-article"), "main", 1).ShouldBe(("main", 1));
    }

    [Fact]
    public void Other_blocks_stay_where_they_were_put()
    {
        BlockPlacement.For(Design(), "related-links", Ad("top-banner"), "side", 2).ShouldBe(("side", 2));
    }
}
