using soft.square.net.ContentDesigner.Rendering.Model;

namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>
/// How the studio draws an ad slot (A2-4): a striped box as high as the slot reserves in the view being shown (the phone's reserve
/// on Mobile and Tablet, the desktop's on Desktop), captioned with what it is and where it goes («إعلان · أعلى الصفحة · ٥٠ بكسل»,
/// «بعد الفقرة ٤»). The studio only draws; the Ads module decides what shows there. Digits follow the UI language.
/// </summary>
public static class AdPreviews
{
    /// <summary>The settings with the ad preview of the view <paramref name="view"/> returns (read at each draw, so a view change shows the right height).</summary>
    public static RenderSettings With(RenderSettings settings, Func<string> view) => settings with { AdPreview = ad => Of(ad, view()) };

    public static AdSlotPreview Of(AdSlotData ad, string view)
    {
        var wide = string.Equals(view, Views.Desktop, StringComparison.OrdinalIgnoreCase);
        var height = wide ? ad.ReserveDesktop : ad.ReserveMobile;
        var caption = L["Ad · {0}", KindLabel(ad.Kind)].Value;
        if (height is > 0) caption += " · " + L["{0} px", StudioDigits.Of(height.Value)].Value;
        if (ad.After is { } paragraph) caption += " · " + L["After paragraph {0}", StudioDigits.Of(paragraph)].Value;
        return new AdSlotPreview(caption, height);
    }

    public static string KindLabel(string kind) => kind switch
    {
        AdSlot.TopBanner => L["Top of the page"],
        AdSlot.InArticle => L["In the article"],
        AdSlot.MobileAnchor => L["Mobile anchor"],
        AdSlot.Rail => L["Side rail"],
        AdSlot.Between => L["Between items"],
        _ => kind
    };
}
