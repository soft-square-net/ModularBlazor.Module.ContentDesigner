using System.Globalization;
using System.Text.Json;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using soft.square.net.Module.ContentDesigner.Panels;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.MudTail;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Share.All;

namespace soft.square.net.Module.ContentDesigner.Tests;

/// <summary>A2-4, the Studio's UI for a module's block: the toolbox entry and the Properties editor, with and without ads.place.</summary>
public sealed class AdSlotStudioUiTests : BunitContext
{
    private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;

    /// <summary>Stands in for the Ads module's editor: shows its parameters and answers a change with a new kind.</summary>
    public sealed class StubEditor : ComponentBase
    {
        [Parameter] public JsonElement? Data { get; set; }
        [Parameter] public bool ReadOnly { get; set; }
        [Parameter] public string? View { get; set; }
        [Parameter] public EventCallback<JsonElement> DataChanged { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder b)
        {
            b.OpenElement(0, "div");
            b.AddAttribute(1, "class", "stub-editor");
            b.AddAttribute(2, "data-readonly", ReadOnly ? "true" : "false");
            b.AddAttribute(3, "data-view", View);
            b.AddContent(4, Data?.GetProperty("slot").GetString());
            b.OpenElement(5, "button");
            b.AddAttribute(6, "type", "button");
            b.AddAttribute(7, "onclick", EventCallback.Factory.Create(this, () => DataChanged.InvokeAsync(
                JsonSerializer.SerializeToElement(new { slot = "rail", kind = "rail" }))));
            b.AddContent(8, "change");
            b.CloseElement();
            b.CloseElement();
        }
    }

    private static readonly ShellContribution Ad = new("Ads:ad-slot", ShellContributionKinds.StudioBlock, "Ad slot", "Ads.Editor", Icon: "megaphone")
    {
        ForStudio = StudioKeys.Studio,
        Titles = new Dictionary<string, string> { ["ar"] = "مساحة إعلان" }
    };

    public AdSlotStudioUiTests()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("ar");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(Substitute.For<IModuleDialogs>());
        Services.AddSingleton(Substitute.For<IPageContext>());
        var http = Substitute.For<IHttpClientFactory>();
        http.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(new System.Net.Http.HttpClientHandler()) { BaseAddress = new Uri("http://localhost/") });
        Services.AddSingleton(http);
        Services.AddSingleton(sp => new MudTailRuntime(sp.GetRequiredService<Microsoft.JSInterop.IJSRuntime>()));
        var blocks = Substitute.For<IStudioBlocks>();
        blocks.BlocksFor(StudioKeys.Studio).Returns([Ad]);
        Services.AddSingleton(blocks);
        var shell = Substitute.For<IShellContributions>();
        shell.ResolveAsync(Ad, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Type?>(typeof(StubEditor)));
        Services.AddSingleton(shell);
    }

    protected override ValueTask DisposeAsyncCore()
    {
        CultureInfo.CurrentUICulture = _culture;
        return base.DisposeAsyncCore();
    }

    private static ContributionContext Open() => new("contentdesigner.pane", StudioKeys.Post, "7");

    private static async Task<StudioSession> SessionAsync(string rights, string select)
    {
        var (session, _) = await AdSlotIntegrationTests.Open(rights);
        // The toolbox shows its palette only with a workspace; the panel under test needs none of its values.
        typeof(StudioSession).GetProperty(nameof(StudioSession.Workspace))!.SetValue(session, new soft.square.net.WebApi.Modules.ContentDesigner.Client.WorkspaceDto());
        session.Select(select);
        return session;
    }

    [Fact]
    public async Task The_toolbox_lists_the_module_block_and_a_click_adds_it_in_one_undo_step()
    {
        var session = await SessionAsync(AdSlotIntegrationTests.Holds, "region:main");
        StudioSessions.Add(session);
        try
        {
            var cut = Render<ToolboxPanel>(p => p.Add(t => t.Context, Open()));
            var entry = cut.WaitForElement("[data-block-entry='ad-slot']");
            entry.TextContent.ShouldContain("مساحة إعلان");
            entry.ClassList.ShouldNotContain("is-disabled");

            var before = session.Current!.AllPlacements.Count(p => p.Block?.Template == "ad-slot");
            entry.Click();
            session.Current!.AllPlacements.Count(p => p.Block?.Template == "ad-slot").ShouldBe(before + 1);
            session.Undo();
            session.Current!.AllPlacements.Count(p => p.Block?.Template == "ad-slot").ShouldBe(before);
        }
        finally { StudioSessions.Remove(session); }
    }

    [Fact]
    public async Task A_top_banner_added_from_the_toolbox_opens_the_main_region_even_when_the_side_region_is_selected()
    {
        var session = await SessionAsync(AdSlotIntegrationTests.Holds, "region:side");
        StudioSessions.Add(session);
        try
        {
            var cut = Render<ToolboxPanel>(p => p.Add(t => t.Context, Open()));
            cut.WaitForElement("[data-block-entry='ad-slot']").Click();

            var added = session.Current!.AllPlacements.Single(p => p.Block?.Template == "ad-slot" && p.Part.EndsWith("-3"));
            added.RegionId.ShouldBe("main");
            DesignEditor.Children(session.Current!, "main")[0].ShouldBe(added.Part);
        }
        finally { StudioSessions.Remove(session); }
    }

    [Fact]
    public async Task Without_ads_place_the_toolbox_entry_is_disabled_with_the_reason_and_adds_nothing()
    {
        var session = await SessionAsync(AdSlotIntegrationTests.NoAds, "region:main");
        StudioSessions.Add(session);
        try
        {
            var cut = Render<ToolboxPanel>(p => p.Add(t => t.Context, Open()));
            var entry = cut.WaitForElement("[data-block-entry='ad-slot']");
            entry.ClassList.ShouldContain("is-disabled");
            entry.QuerySelector("[data-cd='why']")!.TextContent.ShouldContain("ads.place");
            var before = session.Current!.AllPlacements.Count;
            entry.Click();
            session.Current!.AllPlacements.Count.ShouldBe(before);
        }
        finally { StudioSessions.Remove(session); }
    }

    [Fact]
    public async Task Properties_mounts_the_modules_editor_and_its_change_is_one_undo_step_that_keeps_the_part()
    {
        var session = await SessionAsync(AdSlotIntegrationTests.Holds, "block:ad-slot-1");
        StudioSessions.Add(session);
        try
        {
            var cut = Render<PropertiesPanel>(p => p.Add(t => t.Context, Open()));
            var editor = cut.WaitForElement(".stub-editor");
            editor.GetAttribute("data-readonly").ShouldBe("false");
            editor.TextContent.ShouldContain("top-banner");

            // «يطبَّق على»: the ad block's edit reaches Mobile and the Tablet view that follows it, not the Own desktop view.
            cut.Find(".cd-applies [data-view='Mobile']").ShouldNotBeNull();
            cut.Find(".cd-applies [data-view='Tablet']").ShouldNotBeNull();
            cut.FindAll(".cd-applies [data-view='Desktop']").ShouldBeEmpty();

            cut.Find(".stub-editor button").Click();
            var placement = session.Current!.AllPlacements.Single(p => p.Part == "block:ad-slot-1");
            placement.Block!.Data.GetProperty("slot").GetString().ShouldBe("rail");
            session.Undo();
            session.Current!.AllPlacements.Single(p => p.Part == "block:ad-slot-1").Block!.Data.GetProperty("slot").GetString().ShouldBe("top-banner");
        }
        finally { StudioSessions.Remove(session); }
    }

    [Fact]
    public async Task Without_ads_place_the_editor_is_read_only_and_a_change_is_refused()
    {
        var session = await SessionAsync(AdSlotIntegrationTests.NoAds, "block:ad-slot-1");
        StudioSessions.Add(session);
        try
        {
            var cut = Render<PropertiesPanel>(p => p.Add(t => t.Context, Open()));
            cut.WaitForElement(".stub-editor").GetAttribute("data-readonly").ShouldBe("true");
            cut.Find("[data-cd='why']").TextContent.ShouldContain("ads.place");
            cut.Find(".stub-editor button").Click();
            session.Current!.AllPlacements.Single(p => p.Part == "block:ad-slot-1").Block!.Data.GetProperty("slot").GetString().ShouldBe("top-banner");
        }
        finally { StudioSessions.Remove(session); }
    }

    // ───────────── the canvas draws the slot ─────────────

    private static soft.square.net.ContentDesigner.Rendering.TemplateNode AdNode(JsonElement data) =>
        new("ad-slot-1", "ad-slot", data, new Dictionary<string, object>());

    [Fact]
    public void An_ad_slot_is_the_plain_marker_without_a_preview_so_published_pages_do_not_change()
    {
        var cut = Render<soft.square.net.ContentDesigner.Rendering.AdSlotView>(p => p.Add(a => a.Node, AdNode(AdSlotIntegrationTests.AdData("in-article", 4))));
        var box = cut.Find("[data-ad-slot]");
        box.ClassList.ShouldNotContain("cd-ad--preview");
        box.HasAttribute("style").ShouldBeFalse();
        box.HasAttribute("data-cd-caption").ShouldBeFalse();
    }

    [Fact]
    public void The_studio_draws_the_slot_as_a_captioned_box_as_high_as_the_views_reserve_with_arabic_digits()
    {
        var settings = AdPreviews.With(new soft.square.net.ContentDesigner.Rendering.Model.RenderSettings(), () => "Mobile");
        var cut = Render<soft.square.net.ContentDesigner.Rendering.AdSlotView>(p => p
            .Add(a => a.Node, AdNode(AdSlotIntegrationTests.AdData("in-article", 4))).Add(a => a.Settings, settings));
        var box = cut.Find("[data-ad-slot]");
        box.ClassList.ShouldContain("cd-ad--preview");
        box.GetAttribute("style").ShouldBe("min-block-size:100px"); // the phone's reserve
        box.GetAttribute("data-cd-caption").ShouldContain("بعد الفقرة ٤");
        box.GetAttribute("data-cd-caption").ShouldContain("إعلان");
        box.GetAttribute("data-cd-caption").ShouldContain("١٠٠");
        box.GetAttribute("data-block-type").ShouldBe("ad-slot"); // the Writer lock still finds it
    }

    [Fact]
    public void The_desktop_view_draws_the_desktop_reserve()
    {
        var ad = soft.square.net.ContentDesigner.Rendering.Model.AdSlot.Read(AdSlotIntegrationTests.AdData())!;
        AdPreviews.Of(ad, "Desktop").Height.ShouldBe(250);
        AdPreviews.Of(ad, "Mobile").Height.ShouldBe(100);
        AdPreviews.Of(ad, "Tablet").Height.ShouldBe(100);
    }

    // ───────────── the Outputs pane's «الإعلانات» ─────────────

    [Fact]
    public void The_outputs_ads_column_counts_the_markers_of_the_rendered_page_by_kind()
    {
        const string html = """
            <main><div class="cd-ad" data-ad-slot="top-banner" data-ad-kind="top-banner" data-ad-place="ad-slot-1" data-block-type="ad-slot"></div>
            <p>x</p><div class="cd-ad" data-ad-slot="in-article" data-ad-kind="in-article" data-ad-place="ad-slot-2" data-ad-after="4" data-block-type="ad-slot"></div>
            <div class="cd-ad" data-ad-slot="in-article" data-ad-kind="in-article" data-ad-place="ad-slot-3" data-ad-after="8" data-block-type="ad-slot"></div></main>
            """;
        OutputAds.Of(html).ShouldBe([("top-banner", 1), ("in-article", 2)]);
        OutputAds.Summary(html).ShouldBe("٣ · أعلى الصفحة ١، داخل المقال ٢");
        OutputAds.Of("<main><p>no ads</p></main>").ShouldBeEmpty();
        OutputAds.Summary("<main></main>").ShouldBeNull();
    }
}
