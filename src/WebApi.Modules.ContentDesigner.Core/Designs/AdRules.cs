using System.Text.Json;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Core.Designs;

/// <summary>
/// The checks of a design's <c>ad-slot</c> blocks (ads slots plan, §9). They are generic: they read only the block's own data
/// (<c>kind</c>, <c>after</c>, <c>reserve</c>) and never know the ads module's slot types, so a slot type that no longer exists
/// is the ads package's finding, not this one. The marker contract is <c>data-ad-slot</c> (see <c>AdSlot</c> in the renderer).
/// </summary>
internal static class AdRules
{
    private const string Template = "ad-slot";
    private const string TopBanner = "top-banner";
    private const string InArticle = "in-article";
    private const string MobileAnchor = "mobile-anchor";

    /// <summary>Kinds that need room, so the page does not shift when the ad loads.</summary>
    private static readonly string[] NeedRoom = [TopBanner, InArticle, "rail", "between"];

    private sealed record Ad(Placement Placement, int Index, string Kind, int? After, int? ReserveMobile, int? ReserveDesktop);

    private static List<Ad> Ads(ViewDesign design)
    {
        var result = new List<Ad>();
        for (var i = 0; i < design.AllPlacements.Count; i++)
        {
            var placement = design.AllPlacements[i];
            if (placement.Block is not { Template: Template } block || placement.Hidden || block.Data.ValueKind != JsonValueKind.Object) continue;
            var data = block.Data;
            var kind = data.TryGetProperty("kind", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
            if (kind is null) continue;
            int? Number(JsonElement from, string name) => from.ValueKind == JsonValueKind.Object && from.TryGetProperty(name, out var v) && v.TryGetInt32(out var n) ? n : null;
            var reserve = data.TryGetProperty("reserve", out var r) ? r : default;
            result.Add(new Ad(placement, i, kind, Number(data, "after"), Number(reserve, "mobile"), Number(reserve, "desktop")));
        }
        return result;
    }

    /// <summary>The checks of one Own view (the Linked views show their base's, which is checked once).</summary>
    public static void Check(ViewKind view, ViewDesign design, string path, IReadOnlyList<DesignContent> contents, DesignContext context,
        List<DesignProblem> problems)
    {
        var ads = Ads(design);
        if (ads.Count == 0) return;
        var name = Texts.T(view.Key());

        if (ads.Count > context.MaxAdSlotsPerView)
            problems.Add(new(view, ProblemSeverity.Warning, DesignRules.Codes.AdTooMany, path,
                Texts.T("The {0} view has {1} ad slots; more than {2} make the page heavy, and the ad server drops the extra ones.", name, Texts.N(ads.Count), Texts.N(context.MaxAdSlotsPerView))));

        var anchors = ads.Where(a => a.Kind == MobileAnchor).ToList();
        if (anchors.Count > 1)
            problems.Add(new(view, ProblemSeverity.Error, DesignRules.Codes.AdAnchorMany, $"{path}/placements/{anchors[1].Index}",
                Texts.T("The {0} view has {1} sticky mobile anchors: a page has one.", name, Texts.N(anchors.Count))));

        if (view == ViewKind.Mobile)
        {
            var visual = DesignRules.VisualOrder(design, contents).ToList();
            var at = visual.FindIndex(p => p.Kind == PartKind.Prop && p.Key == "headline");
            if (at >= 0 && at + 1 < visual.Count && ads.FirstOrDefault(a => a.Placement.Part == visual[at + 1].ToString()) is { Kind: not TopBanner } near)
                problems.Add(new(view, ProblemSeverity.Warning, DesignRules.Codes.AdNearHeading, $"{path}/placements/{near.Index}",
                    Texts.T("In the {0} view an ad sits right under the headline; only a top banner belongs there.", name)));
        }

        foreach (var ad in ads)
        {
            var at = $"{path}/placements/{ad.Index}";
            var room = view == ViewKind.Desktop ? ad.ReserveDesktop : view == ViewKind.Amp ? 1 : ad.ReserveMobile;
            if (NeedRoom.Contains(ad.Kind) && room is null or 0)
                problems.Add(new(view, ProblemSeverity.Warning, DesignRules.Codes.AdNoReserve, at,
                    Texts.T("The {0} slot in the {1} view reserves no height, so the page shifts when the ad loads.", ad.Kind, name)));
            if (ad.Kind == InArticle)
            {
                if (ad.After is null)
                    problems.Add(new(view, ProblemSeverity.Warning, DesignRules.Codes.AdInBodyAfter, at,
                        Texts.T("The in-article slot in the {0} view does not say which paragraph it follows.", name)));
                else if (context.BodyParagraphs is { } paragraphs && ad.After > paragraphs)
                    problems.Add(new(view, ProblemSeverity.Warning, DesignRules.Codes.AdInBodyAfter, at,
                        Texts.T("The in-article slot in the {0} view follows paragraph {1}, but the body has {2}.", name, Texts.N(ad.After.Value), Texts.N(paragraphs))));
            }
        }
    }

    /// <summary>AMP (Own or Linked): ad blocks are left out of the AMP page until AMP ads exist.</summary>
    public static void InAmp(ViewDesign design, string path, List<DesignProblem> problems)
    {
        var count = Ads(design).Count;
        if (count > 0)
            problems.Add(new(ViewKind.Amp, ProblemSeverity.Warning, DesignRules.Codes.AdInAmp, path,
                Texts.T("The AMP view holds {0} ad slots: they are left out of the AMP page.", Texts.N(count))));
    }
}
