using NSubstitute;
using soft.square.net.ContentDesigner.Rendering.Amp;
using soft.square.net.ContentDesigner.Rendering.Model;
using soft.square.net.WebApi.Modules.ContentDesigner.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.ContentDesigner.UnitTests.Rendering;

/// <summary>
/// The AMP page follows the tenant's brand (2026-12-08): its primary and secondary colors and its font replace MudTail's
/// default palette in the AMP stylesheet; weight is styled like every shared token.
/// </summary>
public class AmpBrandTests
{
    private static readonly RenderTheme Green = new("#0A7C3E", null, "Tajawal, 'Noto Sans Arabic', sans-serif");

    [Fact]
    public void WithoutABrandTheStylesheetIsTheDefault()
    {
        AmpStyles.For(null).ShouldBeSameAs(AmpStyles.Css);
        AmpStyles.For(new RenderTheme()).ShouldBeSameAs(AmpStyles.Css);
        AmpStyles.Css.ShouldContain("[data-mb-fg=\"primary\"]{color:#594ae2}");
    }

    [Fact]
    public void TheBrandsColorsReplaceThePalettesWhereTheThemeTakesThem()
    {
        var css = AmpStyles.For(Green);

        css.ShouldContain("[data-mb-fg=\"primary\"]{color:#0a7c3e}");
        css.ShouldContain("[data-mb-bg=\"brand-1\"]{background-color:#0a7c3e}");
        css.ShouldContain("[data-mb-bg=\"primary\"]:not([data-mb-fg]):not([data-mb-tone]){color:#ffffff}");
        css.ShouldContain("[data-mb-tone=accent]{background-color:#0a7c3e;color:#ffffff}"); // the accent tone is the primary's
        css.ShouldContain("[data-mb-fg=\"secondary\"]{color:#ff4081}"); // the brand sets no secondary: the default stays
        css.ShouldContain("[data-mb-fg=\"accent\"]{color:#2196f3}"); // accent is the palette's info color, not a brand one
        css.ShouldNotContain("#594ae2");
        AmpStyles.For(Green).ShouldBeSameAs(css); // built once per brand
    }

    [Fact]
    public void TheBrandsFontIsTheBodysAndTheHeadings()
    {
        var css = AmpStyles.For(Green);

        css.ShouldStartWith("body{margin:0;font-family:Tajawal, 'Noto Sans Arabic', sans-serif;");
        css.ShouldContain("[data-mb-font=body]{font-family:Tajawal, 'Noto Sans Arabic', sans-serif}");
        css.ShouldContain("[data-mb-font=heading]{font-family:Tajawal, 'Noto Sans Arabic', sans-serif}");
        css.ShouldContain("[data-mb-font=serif]{font-family:Georgia,'Times New Roman','Noto Naskh Arabic',serif}");
    }

    [Theory]
    [InlineData("red;}</style><script>", "x;}body{display:none")]
    [InlineData("#12345", "font</style>")]
    [InlineData("url(#a)", "a{b}")]
    public void ValuesAStylesheetCantSafelyTakeAreLeftOut(string primary, string font)
    {
        new RenderTheme(primary, primary, font).Safe().ShouldBeNull();
        AmpStyles.For(new RenderTheme(primary, primary, font)).ShouldBeSameAs(AmpStyles.Css);
    }

    [Theory]
    [InlineData("#0a7c3e", "#ffffff")]
    [InlineData("#ffeb3b", "#1e293b")]
    [InlineData("#fff", "#1e293b")]
    [InlineData("#000000", "#ffffff")]
    public void TheContrastColorIsTheReadableOne(string background, string contrast) =>
        AmpStyles.ContrastOf(background).ShouldBe(contrast);

    [Fact]
    public void WeightIsStyled()
    {
        AmpStyles.Css.ShouldContain("[data-mb-weight=bold]{font-weight:700}");
        AmpStyles.Css.ShouldContain("[data-mb-weight=normal]{font-weight:400}");
    }

    [Fact]
    public async Task TheWorkbenchsAmpPageIsInTheTenantsBrandAndTheResponsiveOneIsNot()
    {
        var branding = Substitute.For<IBrandingApi>();
        branding.ThemeAsync(Arg.Any<CancellationToken>()).Returns(Green);
        var workbench = Bench.Workbench(branding: branding);
        var ct = TestContext.Current.CancellationToken;

        var amp = await workbench.RenderDraftAsync(Samples.Design(), Samples.Post(), amp: true, null, ct);
        var canonical = await workbench.RenderDraftAsync(Samples.Design(), Samples.Post(), amp: false, null, ct);

        amp.Html.ShouldContain("[data-mb-fg=\"primary\"]{color:#0a7c3e}");
        amp.AmpIssues.ShouldBeEmpty(string.Join("; ", amp.AmpIssues.Select(i => i.Message)));
        canonical.Html.ShouldNotContain("#0a7c3e"); // the responsive page has MudTail's stylesheet, which the client themes
    }

    [Fact]
    public async Task WithoutTheBrandingModuleTheAmpPageHasTheDefaultPalette()
    {
        var amp = await Bench.Workbench().RenderDraftAsync(Samples.Design(), Samples.Post(), amp: true, null, TestContext.Current.CancellationToken);

        amp.Html.ShouldContain("<style amp-custom>" + AmpStyles.Css + "</style>");
    }
}
