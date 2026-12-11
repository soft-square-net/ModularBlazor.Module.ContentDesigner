using soft.square.net.WebApi.Modules.ContentDesigner.UseCases;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Designs;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Core;

/// <summary>The generic design checks of ad slots (ads slots plan, section 9): they read the block's own data and know no slot types.</summary>
public class AdRulesTests
{
    private static DesignContext Context(int max = 6, int? paragraphs = null)
    {
        var post = Samples.Post(2);
        return new DesignContext("post.news", 2,
            [.. Samples.Kind.Values.Select(v => new KindValue(v.Key, v.Required, v.SchemaProperty))],
            PostDocuments.Contents(post),
            post.Contents.Select(c => Samples.Block(c.FieldKey)).DistinctBy(f => f.Key)
                .ToDictionary(f => f.Key, f => (IReadOnlyDictionary<string, IReadOnlyList<string>>)f.Styles.ToDictionary(s => s.Key, s => s.Values)),
            new Dictionary<int, BlockTemplateRef>(), _ => new RendererSupport(true, true), false, max, paragraphs, BlockCatalogIds.Known);
    }

    private static class BlockCatalogIds
    {
        public static bool Known(string template) => template is "related-links" or "ad-slot";
    }

    private static JsonElement Data(string kind, int? after = null, int? mobile = 100, int? desktop = 250)
    {
        var data = new Dictionary<string, object?> { ["slot"] = kind, ["kind"] = kind };
        if (after is not null) data["after"] = after;
        if (mobile is not null || desktop is not null) data["reserve"] = new Dictionary<string, int?> { ["mobile"] = mobile, ["desktop"] = desktop };
        return JsonSerializer.SerializeToElement(data);
    }

    private static Placement Ad(string id, string kind, int order, int? after = null, int? mobile = 100, int? desktop = 250, string region = "body") =>
        new($"block:{id}", region, order, Block: new BlockPart("ad-slot", Data(kind, after, mobile, desktop)));

    /// <summary>The sample design with ad blocks added to its Mobile view (Tablet and AMP follow it) and the given ones to Desktop.</summary>
    private static DesignViews With(IReadOnlyList<Placement> mobile, IReadOnlyList<Placement>? desktop = null)
    {
        var views = Samples.Design();
        return views with
        {
            Mobile = views.Mobile with { Placements = [.. views.Mobile.AllPlacements, .. mobile] },
            Desktop = views.Desktop with { Placements = [.. views.Desktop.AllPlacements, .. desktop ?? []] }
        };
    }

    private static IReadOnlyList<DesignProblem> Ads(DesignViews views, DesignContext? context = null) =>
        [.. DesignRules.Check(views.Checked(), 2, context ?? Context()).Where(p => p.Code.StartsWith("ad-", StringComparison.Ordinal))];

    [Fact]
    public void ADesignWithNoAdBlockHasNoAdProblem() => Ads(Samples.Design()).ShouldBeEmpty();

    [Fact]
    public void AWellPlacedAdSlotHasNoAdProblem() =>
        Ads(With([Ad("ad-slot-1", "top-banner", 5, mobile: 100), Ad("ad-slot-2", "in-article", 6, after: 3)], [Ad("ad-slot-1", "top-banner", 5)]),
            Context()).Where(p => p.View != ViewKind.Amp).ShouldBeEmpty();

    [Fact]
    public void MoreThanTheLimitInOneViewIsAWarning()
    {
        var ads = Enumerable.Range(1, 3).Select(i => Ad($"ad-slot-{i}", "between", 10 + i)).ToList();

        Ads(With(ads), Context(max: 2)).ShouldContain(p => p.Code == DesignRules.Codes.AdTooMany && p.View == ViewKind.Mobile && p.Severity == ProblemSeverity.Warning);
        Ads(With(ads), Context(max: 3)).ShouldNotContain(p => p.Code == DesignRules.Codes.AdTooMany);
    }

    [Fact]
    public void TwoStickyAnchorsInAViewIsAnError()
    {
        var problems = Ads(With([Ad("ad-slot-1", "mobile-anchor", 5, mobile: 0), Ad("ad-slot-2", "mobile-anchor", 6, mobile: 0)]));

        problems.ShouldContain(p => p.Code == DesignRules.Codes.AdAnchorMany && p.Severity == ProblemSeverity.Error && p.View == ViewKind.Mobile);
        Ads(With([Ad("ad-slot-1", "mobile-anchor", 5, mobile: 0)])).ShouldNotContain(p => p.Code == DesignRules.Codes.AdAnchorMany);
    }

    [Fact]
    public void AnAdRightUnderTheHeadlineInMobileOnlyBelongsToATopBanner()
    {
        // The headline is first in "head"; an ad at order 0 of "head" follows it (the sort is stable).
        Ads(With([Ad("ad-slot-1", "in-article", 0, after: 2, region: "head")]))
            .ShouldContain(p => p.Code == DesignRules.Codes.AdNearHeading && p.View == ViewKind.Mobile && p.Severity == ProblemSeverity.Warning);
        Ads(With([Ad("ad-slot-1", "top-banner", 0, region: "head")])).ShouldNotContain(p => p.Code == DesignRules.Codes.AdNearHeading);
        // Desktop is not checked for it.
        Ads(With([], [Ad("ad-slot-1", "in-article", 0, after: 2, region: "head")])).ShouldNotContain(p => p.Code == DesignRules.Codes.AdNearHeading);
    }

    [Fact]
    public void AdBlocksInAmpAreReportedWhenOwnOrLinked()
    {
        // The sample's AMP view follows Mobile, so it holds Mobile's ad blocks.
        var problems = Ads(With([Ad("ad-slot-1", "top-banner", 5), Ad("ad-slot-2", "in-article", 6, after: 3)]));

        problems.ShouldContain(p => p.Code == DesignRules.Codes.AdInAmp && p.View == ViewKind.Amp && p.Message.Contains('2'));
        Ads(Samples.Design()).ShouldNotContain(p => p.Code == DesignRules.Codes.AdInAmp);
    }

    [Fact]
    public void ZeroReservedHeightIsAWarningForAKindThatNeedsRoom()
    {
        Ads(With([Ad("ad-slot-1", "top-banner", 5, mobile: 0)]))
            .ShouldContain(p => p.Code == DesignRules.Codes.AdNoReserve && p.View == ViewKind.Mobile);
        // Desktop reads the desktop height.
        Ads(With([], [Ad("ad-slot-1", "rail", 5, desktop: 0)])).ShouldContain(p => p.Code == DesignRules.Codes.AdNoReserve && p.View == ViewKind.Desktop);
        Ads(With([], [Ad("ad-slot-1", "rail", 5, mobile: 0, desktop: 600)])).ShouldNotContain(p => p.Code == DesignRules.Codes.AdNoReserve);
        // The sticky anchor floats and needs none.
        Ads(With([Ad("ad-slot-1", "mobile-anchor", 5, mobile: 0)])).ShouldNotContain(p => p.Code == DesignRules.Codes.AdNoReserve);
    }

    [Fact]
    public void AnInArticleSlotNeedsAParagraphThatTheBodyHas()
    {
        Ads(With([Ad("ad-slot-1", "in-article", 5)])).ShouldContain(p => p.Code == DesignRules.Codes.AdInBodyAfter);
        Ads(With([Ad("ad-slot-1", "in-article", 5, after: 3)])).ShouldNotContain(p => p.Code == DesignRules.Codes.AdInBodyAfter);
        Ads(With([Ad("ad-slot-1", "in-article", 5, after: 9)]), Context(paragraphs: 4))
            .ShouldContain(p => p.Code == DesignRules.Codes.AdInBodyAfter && p.Message.Contains('4'));
        Ads(With([Ad("ad-slot-1", "in-article", 5, after: 3)]), Context(paragraphs: 4)).ShouldNotContain(p => p.Code == DesignRules.Codes.AdInBodyAfter);
    }

    [Fact]
    public void AHiddenAdBlockIsNotCounted() =>
        Ads(With([Ad("ad-slot-1", "mobile-anchor", 5, mobile: 0), Ad("ad-slot-2", "mobile-anchor", 6, mobile: 0) with { Hidden = true }]))
            .ShouldNotContain(p => p.Code == DesignRules.Codes.AdAnchorMany);

    [Fact]
    public void ABlockOfATemplateTheStudioDoesNotHaveIsAnError()
    {
        var unknown = new Placement("block:zzz-1", "body", 5, Block: new BlockPart("zzz", JsonSerializer.SerializeToElement(new { })));
        DesignRules.Check(With([unknown]).Checked(), 2, Context())
            .ShouldContain(p => p.Code == DesignRules.Codes.BlockTemplate && p.Severity == ProblemSeverity.Error && p.Message.Contains("zzz"));
        // Without a catalog to ask (an older caller) nothing is said.
        DesignRules.Check(With([unknown]).Checked(), 2, Context() with { KnownBlockTemplate = null }).ShouldNotContain(p => p.Message.Contains("zzz"));
    }

    [Fact]
    public void TheLimitIsASettingWithADefaultOfSix()
    {
        new ContentDesignerOptions().Ads.MaxSlots.ShouldBe(6);
        new ContentDesignerOptions { Ads = new AdsOptions { MaxSlotsPerView = 3 } }.Ads.MaxSlots.ShouldBe(3);
        new ContentDesignerOptions { Ads = new AdsOptions { MaxSlotsPerView = 0 } }.Ads.MaxSlots.ShouldBe(6);
    }

    [Fact]
    public void AnArabicStudioReadsTheAdMessagesInArabicIndicDigits()
    {
        var was = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("ar");
        try
        {
            var ads = Enumerable.Range(1, 7).Select(i => Ad($"ad-slot-{i}", "between", 10 + i)).ToList();
            var problems = Ads(With(ads), Context(max: 6));

            var many = problems.First(p => p.Code == DesignRules.Codes.AdTooMany && p.View == ViewKind.Mobile).Message;
            many.ShouldContain("٧");
            many.ShouldContain("٦");
            var amp = problems.First(p => p.Code == DesignRules.Codes.AdInAmp).Message;
            amp.ShouldContain("٧");
            foreach (var message in new[] { many, amp }) message.Any(char.IsAsciiDigit).ShouldBeFalse(message);
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = was; }
    }

    [Fact]
    public void AnEnglishStudioKeepsLatinDigits()
    {
        var ads = Enumerable.Range(1, 7).Select(i => Ad($"ad-slot-{i}", "between", 10 + i)).ToList();

        Ads(With(ads), Context(max: 6)).First(p => p.Code == DesignRules.Codes.AdTooMany).Message.ShouldContain("7");
    }
}
